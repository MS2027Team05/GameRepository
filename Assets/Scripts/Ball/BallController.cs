// BallController.cs
using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

/// <summary>
/// ボール本体のゲームプレイ状態を統括します。
/// 所持・奪取・パス・シュート・解放・リスポーンと、
/// それらに伴うネットワーク同期を管理します。
/// </summary>
/// <remarks>
/// 主な処理の流れ:
/// 1. Host側で取得・奪取・パス・シュート要求を検証します。
/// 2. 所持が成立した場合は所持者情報をNetworkVariableで同期します。
/// 3. 描画専用のVisualRootだけを所持ジョイントへ付け替えます。
/// 4. シュート・強制解放時は親子関係と所持状態を解除し、物理処理へ戻します。
/// 5. 解放直後は元所持者の再取得制限やパス情報を管理します。
/// 6. リスポーン時は所持・パス・物理状態を初期化して指定位置へ戻します。
///
/// Rigidbodyによる自由移動そのものはBallPhysicsControllerへ委譲し、
/// このクラスはボール全体のゲームプレイ状態とネットワーク上の正本を担当します。
/// </remarks>
[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(NetworkTransform))]
public partial class BallController : NetworkBehaviour
{
	[Header("ボールの当たり判定")]
	[Tooltip("ボールの物理衝突とキャッチ判定に使用するColliderです。")]
	[SerializeField] private Collider m_PhysicsCollider;
	[Tooltip("ボール周辺の検知に使用するSensor用Colliderです。")]
	[SerializeField] private Collider m_SensorCollider;

	[Header("所持中の描画")]
	[Tooltip("ボール直下にある描画専用の親Transformです。ColliderやNetworkObjectは含めず、所持中はプレイヤーの所持ジョイントへ移動します。")]
	[SerializeField] private Transform m_VisualRoot;

	[Header("シュート設定")]
	[Tooltip("ボールを射出するときの初速度に使用する値です(おおむねm/s)。")]
	[SerializeField] private float m_ShootPower;

	[Header("再キャッチ防止")]
	[Tooltip("射出または強制解放した元の所持者が、再びキャッチできるまでの時間です(秒)。")]
	[SerializeField] private float m_RepickupDelay;

	[Header("味方パス受取ボーナス判定")]
	[Tooltip("味方パス回復の資格を失効させるボール速度のしきい値です(m/s)。この速度以下になると資格が失われ、再加速しても復活しません。")]
	[SerializeField] private float m_PassBonusMinSpeed;

	[Header("電撃奪取設定")]
	[Tooltip("電撃でボールを奪ったとき、攻撃側プレイヤーまで移動する時間です(秒)。")]
	[SerializeField] private float m_ElectricStealPullDuration = 0.5f;

	private readonly NetworkVariable<ulong> m_CurrentHolderId =
		new NetworkVariable<ulong>();

	private readonly NetworkVariable<ulong>
		m_CurrentHolderNetworkObjectId =
			new NetworkVariable<ulong>();

	private readonly NetworkVariable<bool> m_HasHolder =
		new NetworkVariable<bool>();

	private readonly NetworkVariable<bool> m_IsShotInFlight =
		new NetworkVariable<bool>();

	// 最後にボールを投げたプレイヤーのClientId
	private readonly NetworkVariable<ulong> m_LastThrowerClientId =
		new NetworkVariable<ulong>();

	/// <summary>
	/// 最後にボールを投げたプレイヤーのClientIdを取得します。
	/// </summary>
	public ulong LastThrowerClientId => m_LastThrowerClientId.Value;

	private Rigidbody m_Rigidbody;
	private NetworkTransform m_NetworkTransform;
	private BallPhysicsController m_BallPhysics;
	private BallHoldAttachment m_HoldAttachment;
	private PlayerBallCarrier m_AppliedHolder;
	private Vector3 m_InitialPosition;
	private Quaternion m_InitialRotation;
	private float m_BasePhysicsRadius;
	private float m_BaseSensorRadius;
	private bool m_HasCachedBaseColliderRadii;
	public bool IsMatchPaused { get; private set; }

	// サーバー権限のまま練習ボールの利用者だけを指定します。HostのClientId=0も有効です。
	private readonly NetworkVariable<ulong> m_TutorialClientId = new NetworkVariable<ulong>(ulong.MaxValue);
	private ulong m_PendingTutorialClientId = ulong.MaxValue;
	private readonly NetworkVariable<TutorialStepClearTiming> m_TutorialClearTiming =
		new NetworkVariable<TutorialStepClearTiming>();
	// 達成済みボールのColliderは物理演算には残し、プレイヤーの接地・照準検索から除外します。
	private static readonly HashSet<Collider> m_TutorialClearingColliders = new HashSet<Collider>();
	private Collider[] m_TutorialClearColliders;
	private NetworkObject m_TutorialClearLocalPlayer;
	private Collider[] m_TutorialClearLocalPlayerColliders;

	public bool IsTutorialClearing => IsTutorialBall && m_TutorialClearTiming.Value.IsActive;

	public bool IsTutorialBall => m_TutorialClientId.Value != ulong.MaxValue || m_PendingTutorialClientId != ulong.MaxValue;

	internal void ConfigureTutorialClient(ulong clientId)
	{
		if (!IsSpawned) m_PendingTutorialClientId = clientId;
	}

	public bool CanInteractWithClient(ulong clientId)
	{
		if (IsTutorialBall) return !IsTutorialClearing && m_TutorialClientId.Value == clientId;
		MatchManager match = MatchManager.Instance;
		if (match == null) return true;
		if (match.MatchState == MatchManager.EMatchState.PreparingTutorial) return false;
		if (match.MatchState == MatchManager.EMatchState.Tutorial)
		{
			return match.MatchBall == this && match.IsTutorialFreePractice(clientId);
		}
		return true;
	}

	private void ApplyTutorialPresentation()
	{
		// Hostはサーバーとして全ボールを持つため、他人の練習用描画だけを止めます。
		if (!IsClient || !IsTutorialBall || m_TutorialClientId.Value == NetworkManager.LocalClientId) return;

		// 常時電撃はSpawn後のUpdateでLineRendererやPrefabを生成するため、発生元も停止します。
		foreach (ALightningBolt effect in GetComponentsInChildren<ALightningBolt>(true))
		{
			effect.enabled = false;
		}
		// 描画専用として検証済みの階層だけを停止します。所持時に付け替えても非表示を維持します。
		// NetworkObject・Collider・Rigidbodyを含むボール本体は有効なままです。
		if (m_HoldAttachment != null && m_HoldAttachment.HasVisualRoot)
		{
			m_HoldAttachment.VisualRoot.gameObject.SetActive(false);
		}
		foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
		{
			renderer.forceRenderingOff = true;
		}
		foreach (AudioSource source in GetComponentsInChildren<AudioSource>(true))
		{
			source.mute = true;
		}
	}

	/// <summary>
	/// 課題達成後は取得と達成判定だけを終了し、破棄までボールの物理挙動を維持します。
	/// </summary>
	internal void BeginTutorialClear(TutorialStepClearTiming timing)
	{
		if (!IsServer || !IsSpawned || !IsTutorialBall || IsTutorialClearing || !timing.IsActive) return;

		m_TutorialClearTiming.Value = timing;
		RegisterTutorialClearingColliders();

		// 所持中の場合だけ解放し、プレイヤー側にボール所持の影響を残しません。
		// 既に飛翔中・転動中の場合は、速度、回転、追尾、地形上の物理状態を変更しません。
		if (HasHolder)
		{
			ReleaseBall();
		}

		// 引き寄せ途中でF8を押した場合はCanContinuePullの失敗によって既存の解除処理に進みます。
	}

	internal static bool IsTutorialClearingCollider(Collider collider) =>
		collider != null && m_TutorialClearingColliders.Contains(collider);

	private void HandleTutorialClearTimingChanged(TutorialStepClearTiming previous, TutorialStepClearTiming current)
	{
		if (current.IsActive) RegisterTutorialClearingColliders();
	}

	private void RegisterTutorialClearingColliders()
	{
		if (m_TutorialClearColliders == null)
		{
			m_TutorialClearColliders = GetComponentsInChildren<Collider>(true);
			foreach (Collider collider in m_TutorialClearColliders)
			{
				if (collider != null) m_TutorialClearingColliders.Add(collider);
			}
		}
		RefreshTutorialClearLocalCollisions();
	}

	private void RefreshTutorialClearLocalCollisions()
	{
		// ServerではTutorialBallManagerが全プレイヤーとの衝突を分離します。
		// Remote Clientでも自分のキャラクターとの衝突を分離し、地形のColliderには触れません。
		if (!IsSpawned || !IsClient || IsServer || m_TutorialClearColliders == null) return;
		NetworkObject localPlayer = NetworkManager.LocalClient?.PlayerObject;
		if (localPlayer == null || !localPlayer.IsSpawned) return;
		// 所持解除の同期より先に達成状態が届いた場合は、ボール自身のColliderをPlayer側へ混入させません。
		if (HasHolder || transform.IsChildOf(localPlayer.transform)) return;
		if (m_TutorialClearLocalPlayer != localPlayer || m_TutorialClearLocalPlayerColliders == null)
		{
			m_TutorialClearLocalPlayer = localPlayer;
			m_TutorialClearLocalPlayerColliders = localPlayer.GetComponentsInChildren<Collider>(true);
		}
		TutorialBallManager.IgnorePairs(m_TutorialClearColliders, m_TutorialClearLocalPlayerColliders);
	}

	private void UnregisterTutorialClearingColliders()
	{
		if (m_TutorialClearColliders != null)
		{
			foreach (Collider collider in m_TutorialClearColliders)
			{
				m_TutorialClearingColliders.Remove(collider);
			}
		}
		m_TutorialClearColliders = null;
		m_TutorialClearLocalPlayer = null;
		m_TutorialClearLocalPlayerColliders = null;
	}

	private const float m_RepickupClearDistance = 2.2f;
	private const float m_MaxRepickupLockDuration = 1.0f;
	private const float m_DefaultGoalPassThroughSpeed = 20.0f;

	private bool m_HasRepickupLock;
	private bool m_IsGoalPassThrough;
	private ulong m_LastHolderClientId;
	private Transform m_LastHolderTransform;
	private float m_RepickupUnlockTime;
	private float m_RepickupLockMaxTime;

	private bool m_IsStealing;
	private Coroutine m_ElectricStealCoroutine;

	/// <summary>
	/// 電撃によるボール奪取処理が進行中か取得します。
	/// </summary>
	public bool IsStealing => m_IsStealing;
	internal PlayerBallCarrier CurrentHolder => HasHolder && m_AppliedHolder != null &&
		m_AppliedHolder.OwnerClientId == CurrentHolderId ? m_AppliedHolder : null;

	// Host側で、最後の正常なシュートが味方パスとして受取可能か記録します。
	private bool m_IsPassInFlight;
	private ETeamType m_LastPasserTeam;
	private ulong m_LastPasserClientId;
	private ulong m_LastAssistClientId;
	private int m_CurrentPassChainCount;
	private bool m_IsGoalHomingInFlight;
	private Vector3 m_LastReleaseOrigin;
	private bool m_WasFriendlyPassAssisted;

	/// <summary>
	/// ボールがシュートされたときにHost側で通知します。
	/// </summary>
	public event Action OnShot;

	/// <summary>
	/// タックルなどによってボールが強制解放されたときに
	/// Host側で通知します。
	/// </summary>
	public event Action OnReleased;

	/// <summary>
	/// Host側で味方へのパスが成立したときに通知します(送り手ClientId, 受け手ClientId, パス距離)。
	/// </summary>
	public event Action<ulong, ulong, float> FriendlyPassCompleted;

	/// <summary>
	/// Host側で相手チームの飛翔中ボールをキャッチしてカット/セーブしたときに通知します(取得者ClientId, 取得者チーム, 取得座標, ゴール追尾シュートだったか)。
	/// </summary>
	public event Action<ulong, ETeamType, Vector3, bool> EnemyShotIntercepted;

	/// <summary>
	/// Host側で相手保持者からボールを直接奪取したときに通知します(奪取者ClientId, 奪取者チーム, 奪取座標)。
	/// </summary>
	public event Action<ulong, ETeamType, Vector3> BallStolenFromEnemy;

	/// <summary>
	/// Host側で電撃により相手保持者からボールが引き剥がされた瞬間に通知します(奪取者ClientId, 被奪取者ClientId, 奪取者チーム, 被奪取者チーム, 引き剥がし座標)。
	/// </summary>
	public event Action<ulong, ulong, ETeamType, ETeamType, Vector3> BallStealStartedFromEnemy;

	/// <summary>
	/// 全クライアント向けに、電撃により保持者からボールが引き剥がされた瞬間に通知します(被奪取者ClientId, 被奪取者チーム, 奪取者チーム)。
	/// </summary>
	public static event Action<ulong, ETeamType, ETeamType> BallStolenAlertClient;

	/// <summary>
	/// ボールの所持状態が変化したときに通知します(現在所持されている場合はtrue)。
	/// </summary>
	public event Action<bool> HolderStateChangedClient;

	/// <summary>
	/// ボールがリスポーン/リセットされたときに各端末へ通知します。
	/// </summary>
	public event Action BallRespawnedClient;

	internal BallHoldAttachment HoldAttachment => m_HoldAttachment;
	internal PlayerBallCarrier AppliedHolder => m_AppliedHolder;

	/// <summary>
	/// 見た目のスケール倍率に合わせて、物理用・センサー用のSphereCollider半径を更新します。
	/// </summary>
	internal void SetColliderScaleMultiplier(float scaleMultiplier)
	{
		EnsureBaseColliderRadii();
		float clampedScale = Mathf.Max(0.01f, scaleMultiplier);

		UpdateSphereColliderRadius(m_PhysicsCollider, m_BasePhysicsRadius, clampedScale);
		UpdateSphereColliderRadius(m_SensorCollider, m_BaseSensorRadius, clampedScale);
	}

	private void EnsureBaseColliderRadii()
	{
		if (m_HasCachedBaseColliderRadii)
		{
			return;
		}

		m_HasCachedBaseColliderRadii = true;
		if (m_PhysicsCollider is SphereCollider physicsSphere)
		{
			m_BasePhysicsRadius = physicsSphere.radius;
		}

		if (m_SensorCollider is SphereCollider sensorSphere)
		{
			m_BaseSensorRadius = sensorSphere.radius;
		}
	}

	private static void UpdateSphereColliderRadius(Collider targetCollider, float baseRadius, float scaleMultiplier)
	{
		if (!(targetCollider is SphereCollider sphere) || baseRadius <= 0.0f)
		{
			return;
		}

		float targetRadius = baseRadius * scaleMultiplier;
		if (!Mathf.Approximately(sphere.radius, targetRadius))
		{
			sphere.radius = targetRadius;
		}
	}

	/// <summary>
	/// Host側でボールを投げたときに通知します(投球者ClientId, 味方へのロックオンパスの場合はtrue)。
	/// </summary>
	public event Action<ulong, bool> BallThrownServer;

	/// <summary>
	/// 現在ボールを所持しているプレイヤーのClientIdを取得します。
	/// </summary>
	public ulong CurrentHolderId
	{
		get
		{
			return m_CurrentHolderId.Value;
		}
	}

	/// <summary>
	/// 現在ボールに所持者が存在するか取得します。
	/// </summary>
	public bool HasHolder
	{
		get
		{
			return m_HasHolder.Value;
		}
	}

	/// <summary>
	/// 投球後、停止または所持されるまでの軌跡表示対象か取得します。
	/// </summary>
	public bool IsShotInFlight => IsSpawned && !HasHolder && m_IsShotInFlight.Value;

	/// <summary>
	/// サーバー側で最後にボールを保持または放したプレイヤーのClientIdを取得します。
	/// </summary>
	public ulong LastInteractingClientId => m_HasHolder.Value ? m_CurrentHolderId.Value : m_LastHolderClientId;

	/// <summary>
	/// サーバー側で最後にシュート・パス・解放が行われた座標を取得します。
	/// </summary>
	public Vector3 LastReleaseOrigin => m_HasHolder.Value ? HeldBallPosition : m_LastReleaseOrigin;

	/// <summary>
	/// 描画基準となるTransformを取得します(未設定時は本体Transform)。
	/// </summary>
	public Transform VisualTransform => m_VisualRoot != null ? m_VisualRoot : transform;

	/// <summary>
	/// VisualRootの初期ローカル座標を取得します。
	/// </summary>
	public Vector3 VisualDefaultLocalPosition => (m_HoldAttachment != null && m_HoldAttachment.HasVisualRoot)
		? m_HoldAttachment.OriginalLocalPosition
		: Vector3.zero;

	/// <summary>
	/// VisualRootの初期ローカル回転を取得します。
	/// </summary>
	public Quaternion VisualDefaultLocalRotation => (m_HoldAttachment != null && m_HoldAttachment.HasVisualRoot)
		? m_HoldAttachment.OriginalLocalRotation
		: Quaternion.identity;

	/// <summary>
	/// VisualRootの初期ローカルスケールを取得します。
	/// </summary>
	public Vector3 VisualDefaultLocalScale => (m_HoldAttachment != null && m_HoldAttachment.HasVisualRoot)
		? m_HoldAttachment.OriginalLocalScale
		: Vector3.one;

	/// <summary>
	/// サーバー側で直近のプレーが味方パスを経由していたか取得します。
	/// </summary>
	public bool WasFriendlyPassAssisted => m_WasFriendlyPassAssisted || m_IsPassInFlight;

	/// <summary>
	/// サーバー側で直前に味方パスを出したプレイヤー(アシスト候補)のClientIdを取得します。
	/// </summary>
	public ulong LastAssistClientId => m_LastAssistClientId;

	/// <summary>
	/// サーバー側で現在の攻撃ポゼッションにおける連続パス成功回数を取得します。
	/// </summary>
	public int CurrentPassChainCount => m_CurrentPassChainCount;

	/// <summary>
	/// Rigidbodyの参照を取得します。
	/// </summary>
	private void Awake()
	{
		m_Rigidbody =
			GetComponent<Rigidbody>();
		m_NetworkTransform = GetComponent<NetworkTransform>();
		m_BallPhysics = GetComponent<BallPhysicsController>();
		m_HoldAttachment = new BallHoldAttachment(transform, m_VisualRoot);
		EnsureBaseColliderRadii();
	}

	/// <summary>
	/// NetworkObjectのSpawn時に所持状態の変更通知を登録し、
	/// 現在の所持状態を反映します。
	/// </summary>
	public override void OnNetworkSpawn()
	{
		if (IsServer)
		{
			m_TutorialClientId.Value = m_PendingTutorialClientId;
			m_TutorialClearTiming.Value = default;
			m_HasHolder.Value = false;
			m_CurrentHolderId.Value = 0;
			m_CurrentHolderNetworkObjectId.Value = 0;
			m_IsShotInFlight.Value = false;
			m_IsPassInFlight = false;
			m_LastPasserTeam = ETeamType.None;
			m_LastPasserClientId = 0;
			m_LastAssistClientId = 0;
			m_CurrentPassChainCount = 0;
			m_IsGoalHomingInFlight = false;
			m_IsStealing = false;
			ClearRepickupLock();
			m_InitialPosition = transform.position;
			m_InitialRotation = transform.rotation;
			m_LastReleaseOrigin = m_InitialPosition;
			m_WasFriendlyPassAssisted = false;
			m_LastThrowerClientId.Value = 0;
			SetMatchPaused(MatchManager.Instance != null && MatchManager.Instance.MatchState != MatchManager.EMatchState.Playing);
		}
		ApplyTutorialPresentation();
		m_HasHolder.OnValueChanged +=
			HandleHolderStateChanged;
		m_CurrentHolderNetworkObjectId.OnValueChanged += HandleHolderObjectChanged;
		m_PullVisualState.OnValueChanged += HandlePullVisualChanged;
		m_TutorialClearTiming.OnValueChanged += HandleTutorialClearTimingChanged;
		if (IsTutorialClearing) RegisterTutorialClearingColliders();

		if (m_HasHolder.Value)
		{
			ApplyHolderState(true);
		}
	}

	/// <summary>
	/// アニメーション反映後に、所持ジョイントへ描画とサーバー側のボール本体を合わせます。
	/// </summary>
	private void LateUpdate()
	{
		UpdateBallVisual();
		UpdateThrowFlightVisual();
	}

	private void UpdateBallVisual()
	{
		if (IsSpawned && UpdatePullVisual()) return;
		if (!IsSpawned || !HasHolder)
		{
			return;
		}

		// 途中参加などで所持者が後からSpawnした場合は、参照解決を再試行します。
		if (m_AppliedHolder == null)
		{
			RefreshHolderAttachment();
		}

		if (m_AppliedHolder == null || m_AppliedHolder.BallHoldPoint == null)
		{
			return;
		}

		UpdateHeldBallVisual(m_AppliedHolder);
		if (IsServer)
		{
			UpdateHeldPose();
			ApplyReleaseVisualPose();
		}
	}

	private void FixedUpdate()
	{
		if (IsSpawned && IsTutorialClearing)
		{
			// 所持・復帰などでColliderが再有効化された場合も衝突分離を維持します。
			RefreshTutorialClearLocalCollisions();
		}
		if (!IsSpawned || !IsServer)
		{
			return;
		}

		UpdateRepickupLock();
		UpdatePassBonusEligibility();
		UpdateShotInFlight();
		UpdateFlightAudio();
	}

	/// <summary>
	/// ホストで停止を判定し、停止後は次の投球まで軌跡表示を再開しません。
	/// </summary>
	private void UpdateShotInFlight()
	{
		if (!m_IsShotInFlight.Value || m_IsGoalPassThrough)
		{
			return;
		}

		bool isMoving = m_BallPhysics != null
			? m_BallPhysics.IsMoving
			: m_Rigidbody.linearVelocity.sqrMagnitude > Mathf.Epsilon;
		if (HasHolder || IsMatchPaused || !isMoving)
		{
			m_IsShotInFlight.Value = false;
		}
	}

	/// <summary>
	/// 射出後のボール速度が設定値以下になったら、味方パスの回復資格を失効させます。
	/// 一度失効した資格は、ボールが再加速しても復活しません。
	/// </summary>
	private void UpdatePassBonusEligibility()
	{
		if (!m_IsPassInFlight || m_Rigidbody == null)
		{
			return;
		}

		float minimumSpeed = Mathf.Max(0.0f, m_PassBonusMinSpeed);
		if (m_Rigidbody.linearVelocity.sqrMagnitude > minimumSpeed * minimumSpeed)
		{
			return;
		}

		m_IsPassInFlight = false;
		m_LastPasserTeam = ETeamType.None;
	}

	/// <summary>
	/// NetworkObjectのDespawn時に所持状態の変更通知を解除します。
	/// </summary>
	public override void OnNetworkDespawn()
	{
		EndThrowFlightVisual();
		CancelPullPresentation();
		m_PullVisualState.OnValueChanged -= HandlePullVisualChanged;
		m_TutorialClearTiming.OnValueChanged -= HandleTutorialClearTimingChanged;
		UnregisterTutorialClearingColliders();
		m_FlightAudioPending = false;
		if (m_ElectricStealCoroutine != null)
		{
			StopCoroutine(m_ElectricStealCoroutine);
			m_ElectricStealCoroutine = null;
		}
		m_IsStealing = false;

		m_HasHolder.OnValueChanged -=
			HandleHolderStateChanged;
		m_CurrentHolderNetworkObjectId.OnValueChanged -= HandleHolderObjectChanged;
		ClearHolderAttachment();
	}

	/// <summary>
	/// 指定されたColliderがキャッチ判定用Colliderか確認します。
	/// </summary>
	/// <param name="targetCollider">
	/// 判定対象のColliderです。
	/// </param>
	/// <returns>
	/// キャッチ判定用Colliderの場合はtrueです。
	/// </returns>
	public bool IsCatchCollider(
		Collider targetCollider)
	{
		return targetCollider ==
			m_PhysicsCollider;
	}

	/// <summary>
	/// 指定されたColliderがSensor用Colliderか確認します。
	/// </summary>
	/// <param name="targetCollider">
	/// 判定対象のColliderです。
	/// </param>
	/// <returns>
	/// Sensor用Colliderの場合はtrueです。
	/// </returns>
	public bool IsSensorCollider(
		Collider targetCollider)
	{
		return targetCollider ==
			m_SensorCollider;
	}

	/// <summary>
	/// Host上で指定プレイヤーをボールの所持者として設定します。
	/// </summary>
	public bool TrySetHolder(
		ulong holderClientId,
		ulong holderNetworkObjectId)
	{
		if (!IsServer || !CanPlayMatch() || m_IsStealing || !CanInteractWithClient(holderClientId))
		{
			return false;
		}

		if (m_HasHolder.Value)
		{
			return false;
		}

		UpdateRepickupLock();

		if (m_HasRepickupLock &&
			holderClientId == m_LastHolderClientId)
		{
			return false;
		}

		if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(
			holderNetworkObjectId,
			out NetworkObject holderNetworkObject))
		{
			return false;
		}

		if (holderNetworkObject.OwnerClientId !=
			holderClientId)
		{
			return false;
		}

		PlayerBallCarrier holder =
			holderNetworkObject.GetComponent<PlayerBallCarrier>();

		if (holder == null ||
			holder.BallHoldPoint == null)
		{
			return false;
		}
		if (!holder.CanPickUpBallServer()) return false;

		// キャッチ直前の速度を確認します。AttachToHolder後は速度が0になるため先に判定。
		float stationarySpeed = holder.AcquisitionSettings != null ? holder.AcquisitionSettings.StationarySpeedThreshold : 0f;
		bool flyingCatch = m_IsPassInFlight || m_IsShotInFlight.Value ||
			m_BallPhysics != null && m_BallPhysics.IsMoving ||
			m_Rigidbody.linearVelocity.sqrMagnitude > stationarySpeed * stationarySpeed;
		UpdatePassBonusEligibility();

		if (!AttachToHolder(
			holderNetworkObject,
			holder))
		{
			return false;
		}

		m_CurrentHolderId.Value =
			holderClientId;

		m_CurrentHolderNetworkObjectId.Value =
			holderNetworkObjectId;

		m_HasHolder.Value =
			true;
		holder.NotifyContactAcquiredServer(flyingCatch);
		ClearRepickupLock();
		m_IsShotInFlight.Value = false;

		// 所持確定時に一度だけ判定し、強制ドロップや敵からの取得では付与しません。
		bool wasPassInFlight = m_IsPassInFlight;
		ETeamType previousPasserTeam = m_LastPasserTeam;
		ulong previousPasserClientId = m_LastPasserClientId;
		bool wasGoalHoming = m_IsGoalHomingInFlight;

		PlayerNetworkProfile receiverProfile = holderNetworkObject.GetComponent<PlayerNetworkProfile>();

		m_FlightAudioPending = false;
		// ボールの取得が確定した位置でキャッチ音を再生します。
		PlayBallSoundRpc(
			EGameSound.BallCatch,
			holder.BallHoldPoint.position,
			holderClientId,
			receiverProfile != null ? receiverProfile.Team : ETeamType.None,
			GameSoundBank.Audience(EGameSound.BallCatch));

		bool isFriendlyPass = wasPassInFlight &&
			holderClientId != previousPasserClientId &&
			previousPasserTeam != ETeamType.None &&
			receiverProfile != null &&
			receiverProfile.Team == previousPasserTeam;

		m_IsPassInFlight = false;
		m_LastPasserTeam = ETeamType.None;
		m_IsGoalHomingInFlight = false;
		m_WasFriendlyPassAssisted = isFriendlyPass;

		if (isFriendlyPass)
		{
			m_LastAssistClientId = previousPasserClientId;
			m_CurrentPassChainCount++;
			float passDistance = Vector3.Distance(m_LastReleaseOrigin, holderNetworkObject.transform.position);
			FriendlyPassCompleted?.Invoke(previousPasserClientId, holderClientId, passDistance);
			holder.NotifyFriendlyPassReceivedServer();
		}
		else
		{
			m_LastAssistClientId = 0;
			m_CurrentPassChainCount = 0;

			if (wasPassInFlight &&
				previousPasserTeam != ETeamType.None &&
				receiverProfile != null &&
				receiverProfile.Team != ETeamType.None &&
				receiverProfile.Team != previousPasserTeam)
			{
				EnemyShotIntercepted?.Invoke(
					holderClientId,
					receiverProfile.Team,
					holderNetworkObject.transform.position,
					wasGoalHoming);
			}
		}

		return true;
	}

	/// <summary>
	/// Host上で現在の所持者からボールを奪い、
	/// 指定プレイヤーへ引き寄せて所持者を切り替えます。
	/// </summary>
	public bool TryStealHolder(
		ulong newHolderClientId,
		ulong newHolderNetworkObjectId)
	{
		if (!IsServer || m_IsStealing || !CanPlayMatch() || !CanInteractWithClient(newHolderClientId))
			return false;

		// 攻撃側プレイヤーを取得
		if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(
			newHolderNetworkObjectId,
			out NetworkObject newHolderNetworkObject))
		{
			return false;
		}

		if (newHolderNetworkObject.OwnerClientId != newHolderClientId)
			return false;

		PlayerBallCarrier newHolder =
			newHolderNetworkObject.GetComponent<PlayerBallCarrier>();

		if (newHolder == null ||
			newHolder.BallHoldPoint == null ||
			!newHolder.CanBeginPullServer())
		{
			return false;
		}

		bool stolenFromEnemy = false;
		ETeamType newHolderTeam = ETeamType.None;
		ETeamType oldHolderTeam = ETeamType.None;
		ulong oldHolderClientId = 0;

		// 現在の所持者がいる場合だけ、所持状態を解除
		if (m_HasHolder.Value)
		{
			if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(
				m_CurrentHolderNetworkObjectId.Value,
				out NetworkObject oldHolderNetworkObject))
			{
				return false;
			}

			PlayerBallCarrier oldHolder =
				oldHolderNetworkObject.GetComponent<PlayerBallCarrier>();

			if (oldHolder == null)
				return false;

			PlayerNetworkProfile oldProfile = oldHolderNetworkObject.GetComponent<PlayerNetworkProfile>();
			PlayerNetworkProfile newProfile = newHolderNetworkObject.GetComponent<PlayerNetworkProfile>();
			if (oldProfile != null && newProfile != null &&
				oldProfile.Team != ETeamType.None &&
				newProfile.Team != ETeamType.None &&
				oldProfile.Team != newProfile.Team)
			{
				stolenFromEnemy = true;
				newHolderTeam = newProfile.Team;
				oldHolderTeam = oldProfile.Team;
				oldHolderClientId = oldHolderNetworkObject.OwnerClientId;
			}

			if (!DetachFromHolder())
				return false;

			// 元の所持者の所持状態を解除
			m_HasHolder.Value = false;
			m_CurrentHolderId.Value = 0;
			m_CurrentHolderNetworkObjectId.Value = 0;
			oldHolder.SetBallState(false);

			if (stolenFromEnemy)
			{
				BallStealStartedFromEnemy?.Invoke(
					newHolderNetworkObject.OwnerClientId,
					oldHolderClientId,
					newHolderTeam,
					oldHolderTeam,
					transform.position);
				NotifyBallStolenRpc(oldHolderClientId, oldHolderTeam, newHolderTeam);
			}
		}

		m_FlightAudioPending = false;
		m_IsPassInFlight = false;
		m_IsShotInFlight.Value = false;
		m_LastPasserTeam = ETeamType.None;
		m_LastPasserClientId = 0;
		m_LastAssistClientId = 0;
		m_CurrentPassChainCount = 0;
		m_IsGoalHomingInFlight = false;
		m_WasFriendlyPassAssisted = false;
		ClearRepickupLock();
		m_BallPhysics?.ResetMotionState();

		// 移動中は物理挙動と当たり判定を停止
		m_Rigidbody.linearVelocity = Vector3.zero;
		m_Rigidbody.angularVelocity = Vector3.zero;
		m_Rigidbody.isKinematic = true;

		if (m_PhysicsCollider != null)
		{
			m_PhysicsCollider.enabled = false;
		}

		// 引き寄せ開始
		m_IsStealing = true;

		m_ElectricStealCoroutine =
			StartCoroutine(ElectricStealPullCoroutine(
				newHolderNetworkObject,
				newHolder,
				newHolderClientId,
				newHolderNetworkObjectId,
				stolenFromEnemy,
				newHolderTeam));

		return true;
	}

	/// <summary>
	/// サーバー側で追尾パスが味方ターゲットへ到達した際、通信ラグを待たずに所持確定を試みます。
	/// </summary>
	public bool TryCompleteHomingPassCatch(Transform targetTransform)
	{
		if (!IsServer || targetTransform == null)
		{
			return false;
		}

		NetworkObject targetNetworkObject = targetTransform.GetComponentInParent<NetworkObject>();
		if (targetNetworkObject == null || !targetNetworkObject.IsSpawned)
		{
			return false;
		}

		return TrySetHolder(
			targetNetworkObject.OwnerClientId,
			targetNetworkObject.NetworkObjectId);
	}

	/// <summary>
	/// Transformを持つ対象への追尾パス。
	/// 主に味方プレイヤー用。
	/// </summary>
	public bool TryStartHomingPass(Transform target)
	{
		if (target == null)
		{
			return false;
		}

		PlayerController targetPlayer = target.GetComponentInParent<PlayerController>();
		if (targetPlayer != null)
		{
			// 個別練習のボールは実プレイヤー間のパスを禁止し、本番ボールも個別練習者へは渡しません。
			if (IsTutorialBall || !CanInteractWithClient(targetPlayer.OwnerClientId))
			{
				return false;
			}
		}

		return StartHomingPassInternal(
			target,
			Vector3.zero,
			true);
	}

	/// <summary>
	/// 固定座標への追尾パス。
	/// 主に相手ゴール用。
	/// </summary>
	public bool TryStartHomingPass(Vector3 targetPosition)
	{
		return StartHomingPassInternal(
			null,
			targetPosition,
			false);
	}

	/// <summary>
	/// 追尾パスの共通処理。
	/// </summary>
	private bool StartHomingPassInternal(
		Transform target,
		Vector3 targetPosition,
		bool useTransform)
	{
		if (!IsServer || !CanPlayMatch() || m_IsStealing)
		{
			return false;
		}

		if (!m_HasHolder.Value)
		{
			return false;
		}

		if (m_BallPhysics == null)
		{
			Debug.LogError(
				"[BallController] BallPhysicsControllerが見つかりません。",
				this);

			return false;
		}

		ulong previousHolderClientId =
			m_CurrentHolderId.Value;

		TryGetCurrentHolderInfo(
			out Transform previousHolderTransform,
			out ETeamType passerTeam);

		StartRepickupLock(
			previousHolderClientId,
			previousHolderTransform);

		if (!DetachForHomingPass())
		{
			ClearRepickupLock();
			return false;
		}

		m_HasHolder.Value = false;
		m_CurrentHolderId.Value = 0;
		m_CurrentHolderNetworkObjectId.Value = 0;
		ClearHolderAttachment();

		m_LastPasserTeam = passerTeam;
		m_LastPasserClientId = previousHolderClientId;
		m_LastThrowerClientId.Value = previousHolderClientId;
		m_IsPassInFlight = true;
		m_IsShotInFlight.Value = true;
		m_IsGoalHomingInFlight = !useTransform;
		m_LastReleaseOrigin = transform.position;

		// 対象の種類によって追尾方法を切り替える(初速は通常投げと統一)
		if (useTransform)
		{
			m_BallPhysics.BeginHoming(target, m_ShootPower);
		}
		else
		{
			m_BallPhysics.BeginHoming(targetPosition, m_ShootPower);
		}

		// 味方へのロックオンパス(useTransform=true)とそれ以外のシュート/投げを区別して通知します。
		PlayBallSoundRpc(EGameSound.BallThrow, m_LastReleaseOrigin, previousHolderClientId, passerTeam, GameSoundBank.Audience(EGameSound.BallThrow));
		BeginFlightAudio(previousHolderClientId, passerTeam);
		BallThrownServer?.Invoke(previousHolderClientId, useTransform);
		NotifyTutorialBallAction(previousHolderClientId, useTransform ? ETutorialCondition.Pass : ETutorialCondition.Shoot);

		Debug.Log(
			"[BallController] 追尾パス開始: " +
			(useTransform ? target.name : "EnemyGoal"));

		return true;
	}
	/// <summary>
	/// Host上で所持中のボールを指定方向へ射出します。
	/// </summary>
	public bool TryShoot(Vector3 shootDirection)
	{
		return TryShootInternal(shootDirection, false, Vector3.zero);
	}

	/// <summary>
	/// Hostの射出位置から照準座標へ向かう通常シュートを実行します。
	/// </summary>
	public bool TryShootAt(Vector3 targetPoint, Vector3 fallbackDirection)
	{
		if (float.IsNaN(targetPoint.sqrMagnitude) || float.IsInfinity(targetPoint.sqrMagnitude))
		{
			return false;
		}

		return TryShootInternal(fallbackDirection, true, targetPoint);
	}

	private bool TryShootInternal(Vector3 shootDirection, bool useTargetPoint, Vector3 targetPoint)
	{
		if (!IsServer || !CanPlayMatch() || m_IsStealing)
		{
			return false;
		}

		if (!m_HasHolder.Value)
		{
			return false;
		}

		float directionSquared = shootDirection.sqrMagnitude;
		if (float.IsNaN(directionSquared) || float.IsInfinity(directionSquared) ||
			directionSquared <= 0.000001f)
		{
			return false;
		}

		shootDirection.Normalize();
		if (useTargetPoint)
		{
			// DetachFromHolderと同じHost側の所持姿勢を使用します。
			UpdateHeldPose();
			Vector3 shotCenter = m_PhysicsCollider is SphereCollider sphere
				? sphere.transform.TransformPoint(sphere.center)
				: transform.position;
			shootDirection = ResolveThrowDirection(shotCenter, shootDirection, targetPoint);
		}

		ulong previousHolderClientId =
			m_CurrentHolderId.Value;

		// TryShoot成功時のみ使用するパス元チーム・位置参照を先に取得しておきます。
		TryGetCurrentHolderInfo(
			out Transform previousHolderTransform,
			out ETeamType passerTeam);

		StartRepickupLock(
			previousHolderClientId,
			previousHolderTransform);

		if (!DetachFromHolder(true))
		{
			ClearRepickupLock();

			return false;
		}

		m_HasHolder.Value =
			false;

		m_CurrentHolderId.Value =
			0;

		m_CurrentHolderNetworkObjectId.Value =
			0;

		ClearHolderAttachment();

		m_Rigidbody.linearVelocity =
			shootDirection *
			m_ShootPower;

		m_LastPasserTeam = passerTeam;
		m_LastPasserClientId = previousHolderClientId;
		m_LastThrowerClientId.Value = previousHolderClientId;
		m_IsPassInFlight = true;
		m_IsShotInFlight.Value = true;
		m_IsGoalHomingInFlight = false;
		m_LastReleaseOrigin = transform.position;

		// BallPhysicsControllerへ、
		// シュート開始を通知します。
		OnShot?.Invoke();
		PlayBallSoundRpc(EGameSound.BallThrow, m_LastReleaseOrigin, previousHolderClientId, passerTeam, GameSoundBank.Audience(EGameSound.BallThrow));
		BeginFlightAudio(previousHolderClientId, passerTeam);
		BallThrownServer?.Invoke(previousHolderClientId, false);
		NotifyTutorialBallAction(previousHolderClientId, ETutorialCondition.Shoot);

		return true;
	}

	private void NotifyTutorialBallAction(ulong clientId, ETutorialCondition condition)
	{
		if (!IsServer || !IsTutorialBall) return;
		MatchManager.Instance?.NotifyTutorialBallConditionServer(this, clientId, condition);
	}

	/// <summary>
	/// Host上で現在の所持者からボールを強制的に解放します。
	/// </summary>
	public void ReleaseBall()
	{
		if (!IsServer || m_IsStealing)
		{
			return;
		}

		if (!m_HasHolder.Value)
		{
			return;
		}

		ulong previousHolderClientId =
			m_CurrentHolderId.Value;

		TryGetCurrentHolderInfo(
			out Transform previousHolderTransform,
			out _);

		StartRepickupLock(
			previousHolderClientId,
			previousHolderTransform);

		if (!DetachFromHolder())
		{
			ClearRepickupLock();

			return;
		}

		m_HasHolder.Value =
			false;

		m_CurrentHolderId.Value =
			0;

		m_CurrentHolderNetworkObjectId.Value =
			0;

		ClearHolderAttachment();

		// 強制解放されたボールは、味方パスボーナスの対象外です。
		m_FlightAudioPending = false;
		m_IsPassInFlight = false;
		m_IsShotInFlight.Value = false;
		m_LastPasserTeam = ETeamType.None;
		m_LastPasserClientId = 0;
		m_LastAssistClientId = 0;
		m_CurrentPassChainCount = 0;
		m_IsGoalHomingInFlight = false;
		m_LastReleaseOrigin = transform.position;
		m_WasFriendlyPassAssisted = false;

		// シュートではない解放として、
		// BallPhysicsControllerへ通知します。
		OnReleased?.Invoke();
	}

	/// <summary>
	/// 現在の所持者のTransformと所属チームを取得します。
	/// </summary>
	private void TryGetCurrentHolderInfo(
		out Transform holderTransform,
		out ETeamType holderTeam)
	{
		holderTransform = null;
		holderTeam = ETeamType.None;

		if (NetworkManager != null &&
			NetworkManager.SpawnManager != null &&
			NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(
				m_CurrentHolderNetworkObjectId.Value,
				out NetworkObject currentHolderObject))
		{
			holderTransform = currentHolderObject.transform;
			PlayerNetworkProfile profile = currentHolderObject.GetComponent<PlayerNetworkProfile>();
			if (profile != null)
			{
				holderTeam = profile.Team;
			}
		}
	}

	/// <summary>
	/// 指定プレイヤーに対する再キャッチ禁止状態を開始します。
	/// </summary>
	private void StartRepickupLock(
		ulong holderClientId,
		Transform holderTransform)
	{
		m_LastHolderClientId =
			holderClientId;

		m_LastHolderTransform =
			holderTransform;

		m_RepickupUnlockTime =
			Time.time +
			Mathf.Max(
				0.0f,
				m_RepickupDelay);

		m_RepickupLockMaxTime =
			Time.time +
			Mathf.Max(
				Mathf.Max(0.0f, m_RepickupDelay),
				m_MaxRepickupLockDuration);

		m_HasRepickupLock = true;
	}

	/// <summary>
	/// 追尾パス飛行状態・経過時間・離脱距離に基づき再キャッチ禁止を解除できるか更新します。
	/// </summary>
	private void UpdateRepickupLock()
	{
		if (!m_HasRepickupLock)
		{
			return;
		}

		// 追尾パス飛行中は、壁バウンド等で投球者付近を通過しても自己キャッチしないようロックを維持します。
		if (m_BallPhysics != null && m_BallPhysics.IsHoming)
		{
			return;
		}

		if (Time.time < m_RepickupUnlockTime)
		{
			return;
		}

		if (HasClearedThrowerPickupRange() ||
			Time.time >= m_RepickupLockMaxTime ||
			(m_BallPhysics != null && !m_BallPhysics.IsMoving))
		{
			ClearRepickupLock();
		}
	}

	/// <summary>
	/// ボールが投球者の取得判定圏外へ離れたか判定します。
	/// </summary>
	private bool HasClearedThrowerPickupRange()
	{
		if (m_LastHolderTransform == null)
		{
			return true;
		}

		float sqrDistance = (transform.position - m_LastHolderTransform.position).sqrMagnitude;
		return sqrDistance >= m_RepickupClearDistance * m_RepickupClearDistance;
	}

	/// <summary>
	/// 再キャッチ禁止状態を初期化します。
	/// </summary>
	private void ClearRepickupLock()
	{
		m_HasRepickupLock = false;
		m_LastHolderTransform = null;
		m_RepickupUnlockTime = 0.0f;
		m_RepickupLockMaxTime = 0.0f;
	}

	private bool CanPlayMatch()
	{
		if (IsMatchPaused || IsTutorialClearing) return false;
		MatchManager match = MatchManager.Instance;
		if (IsTutorialBall)
		{
			return match != null && match.MatchState == MatchManager.EMatchState.Tutorial &&
				match.IsTutorialPlayerActive(m_TutorialClientId.Value);
		}
		return match == null || match.MatchState == MatchManager.EMatchState.Playing ||
			(match.MatchState == MatchManager.EMatchState.Tutorial && match.MatchBall == this &&
				match.HasTutorialFreePracticePlayer);
	}

	/// <summary>
	/// サーバー側でボールの物理挙動と取得・シュートを停止します。
	/// </summary>
	public void SetMatchPaused(bool paused)
	{
		if (!IsServer || !IsSpawned) return;
		IsMatchPaused = paused;
		if (paused)
		{
			m_IsGoalPassThrough = false;
			CancelPullPresentation();
			m_IsShotInFlight.Value = false;
		}
		if (!m_Rigidbody.isKinematic)
		{
			m_Rigidbody.linearVelocity = Vector3.zero;
			m_Rigidbody.angularVelocity = Vector3.zero;
		}
		m_Rigidbody.isKinematic = paused || HasHolder;
	}

	/// <summary>
	/// ゴール確定時に再取得・減速・衝突判定を無効化しつつ、進入時の勢いでゴール奥へ突き抜けさせます。
	/// </summary>
	public void PauseForGoalPassThrough(Vector3 goalPosition)
	{
		if (!IsServer || !IsSpawned)
		{
			return;
		}

		Vector3 entryVelocity = m_Rigidbody != null ? m_Rigidbody.linearVelocity : Vector3.zero;
		Transform fallbackDirectionSource = transform;

		if (m_HasHolder.Value)
		{
			TryGetCurrentHolderInfo(out Transform holderTransform, out _);
			if (holderTransform != null)
			{
				fallbackDirectionSource = holderTransform;
				if (holderTransform.TryGetComponent(out Rigidbody holderRigidbody) &&
					holderRigidbody.linearVelocity.sqrMagnitude > entryVelocity.sqrMagnitude)
				{
					entryVelocity = holderRigidbody.linearVelocity;
				}
			}

			PlayerBallCarrier oldHolder = null;
			if (NetworkManager != null &&
				NetworkManager.SpawnManager != null &&
				NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(
					m_CurrentHolderNetworkObjectId.Value,
					out NetworkObject oldHolderNetworkObject))
			{
				oldHolder = oldHolderNetworkObject.GetComponent<PlayerBallCarrier>();
			}

			if (oldHolder == null)
			{
				oldHolder = m_AppliedHolder;
			}

			if (DetachFromHolder())
			{
				m_HasHolder.Value = false;
				m_CurrentHolderId.Value = 0;
				m_CurrentHolderNetworkObjectId.Value = 0;
				ClearHolderAttachment();
				oldHolder?.SetBallState(false);
			}
		}

		CancelPullPresentation();
		if (m_ElectricStealCoroutine != null)
		{
			StopCoroutine(m_ElectricStealCoroutine);
			m_ElectricStealCoroutine = null;
		}

		m_IsStealing = false;
		m_IsPassInFlight = false;
		m_IsGoalHomingInFlight = false;
		IsMatchPaused = true;
		m_IsGoalPassThrough = true;
		ClearRepickupLock();
		m_BallPhysics?.ResetMotionState();

		if (m_PhysicsCollider != null)
		{
			m_PhysicsCollider.enabled = false;
		}

		float minSpeed = m_ShootPower > 0.1f ? m_ShootPower : m_DefaultGoalPassThroughSpeed;
		Vector3 passThroughVelocity = ResolveGoalPassThroughVelocity(
			entryVelocity,
			goalPosition,
			fallbackDirectionSource,
			minSpeed);

		if (m_Rigidbody != null)
		{
			m_Rigidbody.useGravity = false;
			m_Rigidbody.isKinematic = false;
			m_Rigidbody.angularVelocity = Vector3.zero;
			m_Rigidbody.linearVelocity = passThroughVelocity;
		}

		// ゴールを突き抜ける間の軌跡表示を維持します。
		m_IsShotInFlight.Value = true;
	}

	private Vector3 ResolveGoalPassThroughVelocity(
		Vector3 entryVelocity,
		Vector3 goalPosition,
		Transform fallbackDirectionSource,
		float minSpeed)
	{
		float speedSqr = entryVelocity.sqrMagnitude;
		if (speedSqr >= minSpeed * minSpeed)
		{
			return entryVelocity;
		}

		if (speedSqr > 0.01f)
		{
			return entryVelocity.normalized * minSpeed;
		}

		Vector3 toGoal = goalPosition - transform.position;
		if (toGoal.sqrMagnitude > 0.001f)
		{
			return toGoal.normalized * minSpeed;
		}

		Vector3 forward = fallbackDirectionSource != null ? fallbackDirectionSource.forward : Vector3.forward;
		return forward.sqrMagnitude > 0.001f ? forward.normalized * minSpeed : Vector3.forward * minSpeed;
	}

	/// <summary>
	/// 所持・再取得制限・物理状態を初期化し、生成時の位置へ戻して静止させます。
	/// </summary>
	public bool ResetForRestart()
	{
		if (!IsServer || !IsSpawned)
		{
			return false;
		}

		bool resetSucceeded = RespawnAtInitialPosition();
		SetMatchPaused(true);
		return resetSucceeded;
	}

	/// <summary>
	/// シーン遷移やプレイヤーDespawnの直前に、ボールの所持状態と親子関係を確実に解除して静止させます。
	/// </summary>
	public void PrepareForSceneTransition()
	{
		if (!IsServer || !IsSpawned)
		{
			return;
		}

		ResetForRestart();
		if (m_Rigidbody != null)
		{
			m_Rigidbody.isKinematic = true;
		}
	}

	/// <summary>
	/// 場外復帰時の初期候補位置です。
	/// </summary>
	internal Vector3 InitialRespawnPosition => m_InitialPosition;

	/// <summary>
	/// 物理本体の更新順序に依存せず、所持ジョイント上の球中心と半径を計算します。
	/// 描画の装着時と同様に、ジョイントのScaleでは球の大きさを変更しません。
	/// </summary>
	internal bool TryGetHeldSphere(Transform holdPoint, out Vector3 center, out float radius)
	{
		center = Vector3.zero;
		radius = 0f;
		if (holdPoint == null || !(m_PhysicsCollider is SphereCollider sphere)) return false;
		Vector3 scale = sphere.transform.lossyScale;
		radius = sphere.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
		Vector3 offset = Quaternion.Inverse(transform.rotation) * (sphere.transform.TransformPoint(sphere.center) - transform.position);
		center = holdPoint.position + holdPoint.rotation * offset;
		return radius > 0f && !float.IsNaN(radius) && !float.IsInfinity(radius) &&
			!float.IsNaN(center.sqrMagnitude) && !float.IsInfinity(center.sqrMagnitude);
	}

	/// <summary>
	/// 初期回転で復帰する際の球中心OffsetとWorld半径を取得します。
	/// Colliderの無効化中もboundsに依存せず計算します。
	/// </summary>
	internal bool TryGetRespawnSphere(out Vector3 centerOffset, out float radius, out SphereCollider sphere)
	{
		centerOffset = Vector3.zero;
		radius = 0.0f;
		sphere = m_PhysicsCollider as SphereCollider;
		if (sphere == null)
		{
			return false;
		}

		Vector3 scale = sphere.transform.lossyScale;
		radius = sphere.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
		Vector3 currentOffset = sphere.transform.TransformPoint(sphere.center) - transform.position;
		centerOffset = m_InitialRotation * Quaternion.Inverse(transform.rotation) * currentOffset;
		return radius > 0.0f && !float.IsInfinity(radius) &&
			!float.IsNaN(centerOffset.sqrMagnitude) && !float.IsInfinity(centerOffset.sqrMagnitude);
	}

	/// <summary>
	/// 試合の停止状態を維持し、所持・投球・物理状態を初期化して生成時の位置へ戻します。
	/// </summary>
	public bool RespawnAtInitialPosition()
	{
		return RespawnAtPosition(
			m_InitialPosition);
	}

	/// <summary>
	/// 試合の停止状態を維持し、所持・投球・物理状態を初期化して指定位置へ戻します。
	/// </summary>
	/// <param name="respawnPosition">
	/// ボールを復帰させるWorld座標です。
	/// </param>
	public bool RespawnAtPosition(
		Vector3 respawnPosition)
	{
		if (!IsServer || !IsSpawned)
		{
			return false;
		}

		CancelPullPresentation();
		if (m_ElectricStealCoroutine != null)
		{
			StopCoroutine(m_ElectricStealCoroutine);
			m_ElectricStealCoroutine = null;
		}
		m_IsStealing = false;
		m_IsGoalPassThrough = false;
		if (m_PhysicsCollider != null)
		{
			m_PhysicsCollider.enabled = true;
		}

		m_FlightAudioPending = false;
		m_IsShotInFlight.Value = false;
		ReleaseBall();
		if (HasHolder || (transform.parent != null && !NetworkObject.TryRemoveParent(true)))
		{
			return false;
		}

		m_IsPassInFlight = false;
		m_LastPasserTeam = ETeamType.None;
		ClearRepickupLock();
		m_LastHolderClientId = 0;
		m_LastPasserClientId = 0;
		m_LastAssistClientId = 0;
		m_CurrentPassChainCount = 0;
		m_IsGoalHomingInFlight = false;
		m_CurrentHolderId.Value = 0;
		m_CurrentHolderNetworkObjectId.Value = 0;
		ClearHolderAttachment();
		m_LastReleaseOrigin = respawnPosition;
		m_WasFriendlyPassAssisted = false;
		m_BallPhysics?.ResetMotionState();
		m_Rigidbody.isKinematic = false;
		m_Rigidbody.useGravity = false;
		m_Rigidbody.linearVelocity = Vector3.zero;
		m_Rigidbody.angularVelocity = Vector3.zero;
		m_NetworkTransform.Teleport(
			respawnPosition,
			m_InitialRotation,
			transform.localScale);
		SetMatchPaused(IsMatchPaused);
		NotifyBallRespawnedRpc();
		return true;
	}

	/// <summary>
	/// 場外復帰時にSurfaceから離すためのボール物理Collider半径を取得します。
	/// </summary>
	public float GetPhysicsColliderWorldRadius()
	{
		if (m_PhysicsCollider == null)
		{
			return 0.0f;
		}

		Vector3 extents =
			m_PhysicsCollider.bounds.extents;

		return Mathf.Max(
			extents.x,
			Mathf.Max(
				extents.y,
				extents.z));
	}

	/// <summary>
	/// NetworkVariableの所持状態変更を
	/// ローカル状態へ反映します。
	/// </summary>
	private void HandleHolderStateChanged(
		bool previousValue,
		bool newValue)
	{
		ApplyHolderState(
			newValue);
		HolderStateChangedClient?.Invoke(newValue);
	}

	/// <summary>
	/// 所持中の直接奪取も含め、所持者の変更を各端末へ反映します。
	/// </summary>
	private void HandleHolderObjectChanged(ulong previousValue, ulong newValue)
	{
		RefreshHolderAttachment();
	}

	/// <summary>
	/// 所持状態に合わせてColliderと
	/// プレイヤー側の状態を更新します。
	/// </summary>
	private void ApplyHolderState(
		bool hasHolder)
	{
		if (m_PhysicsCollider != null)
		{
			m_PhysicsCollider.enabled =
				!hasHolder;
		}

		if (m_SensorCollider != null)
		{
			m_SensorCollider.enabled =
				true;
		}

		RefreshHolderAttachment();
	}

	/// <summary>
	/// Host上でボールを指定プレイヤーへ親子付けし、
	/// 所持位置へ移動します。
	/// </summary>
	private bool AttachToHolder(
		NetworkObject holderNetworkObject,
		PlayerBallCarrier holder)
	{
		if (!IsServer)
		{
			return false;
		}

		// Surface Physics中は既にKinematicのため、
		// Dynamic状態の場合だけ速度を停止します。
		if (!m_Rigidbody.isKinematic)
		{
			m_Rigidbody.linearVelocity =
				Vector3.zero;

			m_Rigidbody.angularVelocity =
				Vector3.zero;
		}

		m_Rigidbody.isKinematic =
			true;

		if (m_PhysicsCollider != null)
		{
			m_PhysicsCollider.enabled =
				false;
		}

		bool parentSucceeded =
			NetworkObject.TrySetParent(
				holderNetworkObject,
				true);

		if (!parentSucceeded)
		{
			if (m_PhysicsCollider != null)
			{
				m_PhysicsCollider.enabled =
					true;
			}

			m_Rigidbody.isKinematic =
				false;

			return false;
		}

		transform.SetPositionAndRotation(
			holder.BallHoldPoint.position,
			holder.BallHoldPoint.rotation);

		if (m_NetworkTransform != null && m_NetworkTransform.CanCommitToTransform)
		{
			bool useLocalSpace = m_NetworkTransform.InLocalSpace;
			m_NetworkTransform.Teleport(
				useLocalSpace ? transform.localPosition : transform.position,
				useLocalSpace ? transform.localRotation : transform.rotation,
				transform.localScale);
		}

		return true;
	}

	/// <summary>
	/// Host上でボールと所持者の親子関係を解除し、
	/// Rigidbodyによる物理挙動へ戻します。
	/// </summary>
	private bool DetachFromHolder(bool synchronizeReleasePose = false)
	{
		if (!IsServer)
		{
			return false;
		}

		// 射出要求を処理した時点のジョイント位置から解放します。
		UpdateHeldPose();
		bool wasParented = transform.parent != null;

		if (transform.parent != null)
		{
			bool removeSucceeded =
				NetworkObject.TryRemoveParent(
					true);

			if (!removeSucceeded)
			{
				return false;
			}
		}

		// 投球・追尾パスだけ、親子解除後の正式な射出座標で補間を初期化します。
		// 非所持中はワールド座標とローカル座標が一致します。
		if (synchronizeReleasePose && wasParented && transform.parent == null &&
			m_NetworkTransform != null && m_NetworkTransform.CanCommitToTransform)
		{
			m_NetworkTransform.Teleport(transform.position, transform.rotation, transform.localScale);
		}

		ResetReleaseVisual();
		m_HoldAttachment.Restore();
		ClearHolderAttachment();

		m_Rigidbody.isKinematic =
			false;

		if (m_PhysicsCollider != null)
		{
			m_PhysicsCollider.enabled =
				true;
		}

		return true;
	}

	/// <summary>
	/// 同期された所持者を解決し、プレイヤーの所持状態と描画の親を更新します。
	/// </summary>
	private void RefreshHolderAttachment()
	{
		PlayerBallCarrier holder = null;
		if (HasHolder && NetworkManager != null && NetworkManager.SpawnManager != null && NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(
			m_CurrentHolderNetworkObjectId.Value, out NetworkObject holderNetworkObject))
		{
			holder = holderNetworkObject.GetComponent<PlayerBallCarrier>();
		}

		if (m_AppliedHolder != holder)
		{
			ClearHolderAttachment();
			if (holder != null) EndThrowFlightVisual();
			m_AppliedHolder = holder;
			// 再取得時に前の投球のフォロースルーを新しい手離れとして扱いません。
			m_ThrowVersionAtPickup = holder != null && holder.ThrowAnimation != null ? holder.ThrowAnimation.ThrowVersion : 0;
		}

		if (holder == null)
		{
			return;
		}

		holder.SetBallState(true, this);
		UpdateHeldBallVisual(holder);
	}

	/// <summary>
	/// 旧所持者の状態を解除し、描画をボール本体へ戻します。
	/// </summary>
	private void ClearHolderAttachment()
	{
		if (m_AppliedHolder != null)
		{
			// 所持者IDが先に更新される場合も、照準を消す前に手離れ位置を引き継ぎます。
			BeginDetachedThrowVisual(m_AppliedHolder);
			m_AppliedHolder.SetBallState(false);
		}

		m_AppliedHolder = null;
		ResetReleaseVisual();
		m_HoldAttachment?.Restore();
	}

	/// <summary>
	/// Clientでは本体の親子関係を先に確認し、所持情報の受信順序に関係なく描画を切り替えます。
	/// </summary>
	private void UpdateHeldBallVisual(PlayerBallCarrier holder)
	{
		if (UpdateReleaseVisual(holder)) return;

		m_HoldAttachment.Attach(holder.BallHoldPoint);
	}

	/// <summary>
	/// 通信・物理用の本体を、描画と同じ所持ジョイント位置へ合わせます。
	/// </summary>
	private void UpdateHeldPose()
	{
		if (m_AppliedHolder == null || m_AppliedHolder.BallHoldPoint == null)
		{
			return;
		}

		Transform holdPoint = m_AppliedHolder.BallHoldPoint;
		transform.SetPositionAndRotation(holdPoint.position, holdPoint.rotation);
	}

	[Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
	private void NotifyBallStolenRpc(ulong victimClientId, ETeamType victimTeam, ETeamType stealerTeam)
	{
		BallStolenAlertClient?.Invoke(victimClientId, victimTeam, stealerTeam);
	}

	[Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
	private void NotifyBallRespawnedRpc()
	{
		BallRespawnedClient?.Invoke();
	}

}
