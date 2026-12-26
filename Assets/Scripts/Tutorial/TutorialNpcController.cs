using System;
using System.Collections;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// チュートリアル用NPC(敵NPC/味方NPC共用)の外部窓口・状態管理・向き制御・スタン管理を担当するクラス。
/// チュートリアル管理システムやUIからは本クラスのメソッド・イベント経由で制御します。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(PlayerNetworkProfile))]
[RequireComponent(typeof(PlayerBallCarrier))]
[RequireComponent(typeof(PlayerAnimationController))]
[RequireComponent(typeof(TutorialScope))]
[RequireComponent(typeof(TutorialNpcBallAction))]
public sealed class TutorialNpcController : NetworkBehaviour, IStunnable
{
	[Header("回転追従設定")]
	[SerializeField] private float m_LookTurnSpeedDegrees;

	private readonly NetworkVariable<ETutorialNpcRole> m_Role = new NetworkVariable<ETutorialNpcRole>(
		ETutorialNpcRole.Enemy,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Server);

	private readonly NetworkVariable<bool> m_IsStunned = new NetworkVariable<bool>(
		false,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Server);

	private PlayerNetworkProfile m_Profile;
	private PlayerBallCarrier m_BallCarrier;
	private TutorialScope m_TutorialScope;
	private TutorialNpcBallAction m_BallAction;

	private Transform m_LookTarget;
	private BallController m_SubscribedBall;
	private Coroutine m_StunCoroutine;

	/// <summary>
	/// このNPCを担当するプレイヤーのClientIdを取得します。
	/// </summary>
	public ulong AssignedPlayerClientId => m_TutorialScope != null ? m_TutorialScope.AssignedClientId : 0;

	/// <summary>
	/// このNPCの所属チームを取得します。
	/// </summary>
	public ETeamType Team => m_Profile != null ? m_Profile.Team : ETeamType.None;

	/// <summary>
	/// このNPCの役割(敵/味方)を取得します。
	/// </summary>
	public ETutorialNpcRole Role => m_Role.Value;

	/// <summary>
	/// このNPCが現在ボールを保持しているか取得します。
	/// </summary>
	public bool HasBall => m_BallCarrier != null && m_BallCarrier.HasBall;

	/// <summary>
	/// このNPCが現在スタン状態か取得します(IStunnable)。
	/// </summary>
	public bool IsStunned => m_IsStunned.Value;

	/// <summary>
	/// NPCがボールを保持完了した際に通知します(対象NPC, 保持ボール)。
	/// 敵NPCの奪取完了および味方NPCのパス受取完了の検知に使用します。
	/// </summary>
	public event Action<TutorialNpcController, BallController> BallAcquired;

	/// <summary>
	/// NPCが保持していたボールを電撃奪取された際に通知します(対象NPC, 奪取者ClientId)。
	/// </summary>
	public event Action<TutorialNpcController, ulong> BallStolenFromNpc;

	/// <summary>
	/// 味方NPCが対象プレイヤーへ追尾パスを射出した際に通知します(対象NPC, 送信先NetworkObject)。
	/// </summary>
	public event Action<TutorialNpcController, NetworkObject> PassDispatched;

	/// <summary>
	/// NPCがスタン状態に入った際に通知します(対象NPC, 継続秒数)。
	/// </summary>
	public event Action<TutorialNpcController, float> StunStarted;

	private void Awake()
	{
		m_Profile = GetComponent<PlayerNetworkProfile>();
		m_BallCarrier = GetComponent<PlayerBallCarrier>();
		m_TutorialScope = GetComponent<TutorialScope>();
		m_BallAction = GetComponent<TutorialNpcBallAction>();

		// NPCは接触トリガーによる意図しない自動取得を無効化し、明示コマンド・追尾着弾でのみ保持します。
		m_BallCarrier.SetAutoPickupEnabled(false);
	}

	private void OnEnable()
	{
		if (m_BallCarrier != null)
		{
			m_BallCarrier.BallStateChanged += HandleBallStateChanged;
		}

		if (m_BallAction != null)
		{
			m_BallAction.PassDispatched += HandlePassDispatched;
		}
	}

	private void OnDisable()
	{
		if (m_BallCarrier != null)
		{
			m_BallCarrier.BallStateChanged -= HandleBallStateChanged;
		}

		if (m_BallAction != null)
		{
			m_BallAction.PassDispatched -= HandlePassDispatched;
		}

		UnsubscribeFromBall();
	}

	public override void OnNetworkSpawn()
	{
		m_BallCarrier.SetAutoPickupEnabled(false);

		if (IsServer)
		{
			m_IsStunned.Value = false;
		}
	}

	public override void OnNetworkDespawn()
	{
		StopStunRoutine();
		UnsubscribeFromBall();
		m_BallAction?.CancelPendingActions();
		m_LookTarget = null;
	}

	private void Update()
	{
		if (!IsSpawned || !IsServer || m_LookTarget == null || IsStunned)
		{
			return;
		}

		Vector3 toTarget = m_LookTarget.position - transform.position;
		toTarget.y = 0f;
		if (toTarget.sqrMagnitude <= 0.0001f)
		{
			return;
		}

		Quaternion targetRotation = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
		if (m_LookTurnSpeedDegrees <= 0f)
		{
			transform.rotation = targetRotation;
			return;
		}

		transform.rotation = Quaternion.RotateTowards(
			transform.rotation,
			targetRotation,
			m_LookTurnSpeedDegrees * Time.deltaTime);
	}

	/// <summary>
	/// 担当プレイヤーのClientIdとチームをもとに、NPCのスコープ・役割・外見・名前をサーバー側で初期化します。
	/// </summary>
	public void InitializeNpc(
		ulong assignedPlayerClientId,
		ETeamType playerTeam,
		ETutorialNpcRole role,
		string displayName,
		ECharacterType characterType,
		EHighlightColor highlightColor)
	{
		if (!IsServer)
		{
			return;
		}

		ETeamType npcTeam = ResolveNpcTeam(playerTeam, role);
		m_Role.Value = role;
		m_TutorialScope.ConfigureScope(assignedPlayerClientId);

		LobbyPlayerData profileData = new LobbyPlayerData(
			NetworkManager != null ? NetworkManager.ServerClientId : 0,
			new FixedString64Bytes(displayName ?? string.Empty))
		{
			Team = npcTeam,
			CharacterType = characterType,
			HighlightColor = highlightColor
		};

		m_Profile.InitializeProfile(profileData);
		ResetNpcActionState();
	}

	/// <summary>
	/// ScriptableObjectプリセットをもとにNPCを初期化します。
	/// </summary>
	public void InitializeNpc(
		ulong assignedPlayerClientId,
		ETeamType playerTeam,
		TutorialNpcProfilePreset preset)
	{
		if (preset == null)
		{
			Debug.LogError("[TutorialNpcController] TutorialNpcProfilePresetが未指定です。", this);
			return;
		}

		InitializeNpc(
			assignedPlayerClientId,
			playerTeam,
			preset.Role,
			preset.DisplayName,
			preset.CharacterType,
			preset.HighlightColor);
	}

	/// <summary>
	/// 敵NPCとして指定ボールの奪取を開始します。
	/// インゲームと同一の電撃チャージ・発射・引き寄せ・スタン手順を実行します。
	/// </summary>
	public bool CommandStealBall(BallController ball)
	{
		if (!IsServer || !IsSpawned || m_BallAction == null)
		{
			return false;
		}

		if (ball != null && !m_TutorialScope.IsScoped)
		{
			Debug.LogWarning("[TutorialNpcController] InitializeNpcでスコープを設定してから奪取命令を呼び出してください。", this);
			return false;
		}

		return m_BallAction.BeginSteal(ball);
	}

	/// <summary>
	/// 味方NPCとして保持中のボールを指定プレイヤーへ追尾パスで返球します。
	/// インゲームと同一の投球モーション・手離れ射出手順を実行します。
	/// </summary>
	public bool CommandPassToPlayer(NetworkObject targetPlayer)
	{
		if (!IsServer || !IsSpawned || m_BallAction == null)
		{
			return false;
		}

		return m_BallAction.BeginPassToPlayer(targetPlayer);
	}

	/// <summary>
	/// NPCが注視して向きを合わせる対象を設定します(nullで解除)。
	/// </summary>
	public void SetLookTarget(Transform target)
	{
		m_LookTarget = target;
	}

	/// <summary>
	/// NPCの進行中アクション・スタン状態をリセットします。
	/// </summary>
	public void ResetNpcActionState()
	{
		if (!IsServer)
		{
			return;
		}

		StopStunRoutine();
		m_IsStunned.Value = false;
		m_BallAction?.CancelPendingActions();
	}

	/// <summary>
	/// チュートリアル終了時や本戦移行時にNPCをネットワーク破棄します。
	/// </summary>
	public void DespawnNpc()
	{
		if (!IsServer || NetworkObject == null || !NetworkObject.IsSpawned)
		{
			return;
		}

		ResetNpcActionState();
		NetworkObject.Despawn(true);
	}

	/// <summary>
	/// サーバー側から発生時刻付きでスタンを適用します(IStunnable)。
	/// </summary>
	public void ApplyTimedStunServer(float duration, double serverAppliedAt)
	{
		if (!IsServer || !IsSpawned)
		{
			return;
		}

		double elapsed = Math.Max(0d, NetworkManager.ServerTime.Time - serverAppliedAt);
		float remaining = Mathf.Max(0f, duration - (float)elapsed);
		if (remaining <= 0f)
		{
			return;
		}

		StopStunRoutine();
		m_BallAction?.CancelPendingActions();
		m_StunCoroutine = StartCoroutine(StunRoutine(remaining));
		StunStarted?.Invoke(this, remaining);
	}

	private IEnumerator StunRoutine(float duration)
	{
		m_IsStunned.Value = true;
		yield return new WaitForSeconds(duration);
		m_IsStunned.Value = false;
		m_StunCoroutine = null;
	}

	private void StopStunRoutine()
	{
		if (m_StunCoroutine != null)
		{
			StopCoroutine(m_StunCoroutine);
			m_StunCoroutine = null;
		}
	}

	private void HandleBallStateChanged(bool hasBall, BallController ball)
	{
		if (!IsServer)
		{
			return;
		}

		if (hasBall)
		{
			SubscribeToBall(ball);
			BallAcquired?.Invoke(this, ball);
		}
		else
		{
			UnsubscribeFromBall();
		}
	}

	private void SubscribeToBall(BallController ball)
	{
		if (m_SubscribedBall == ball)
		{
			return;
		}

		UnsubscribeFromBall();
		m_SubscribedBall = ball;
		if (m_SubscribedBall != null)
		{
			m_SubscribedBall.BallDetachedByStealServer += HandleBallDetachedByStealServer;
		}
	}

	private void UnsubscribeFromBall()
	{
		if (m_SubscribedBall != null)
		{
			m_SubscribedBall.BallDetachedByStealServer -= HandleBallDetachedByStealServer;
			m_SubscribedBall = null;
		}
	}

	private void HandleBallDetachedByStealServer(ulong stealerClientId, ulong victimNetworkObjectId)
	{
		if (!IsServer || NetworkObject == null || victimNetworkObjectId != NetworkObjectId)
		{
			return;
		}

		BallStolenFromNpc?.Invoke(this, stealerClientId);
	}

	private void HandlePassDispatched(NetworkObject targetPlayer)
	{
		PassDispatched?.Invoke(this, targetPlayer);
	}

	private static ETeamType ResolveNpcTeam(ETeamType playerTeam, ETutorialNpcRole role)
	{
		if (role == ETutorialNpcRole.Ally)
		{
			return playerTeam;
		}

		return playerTeam switch
		{
			ETeamType.Red => ETeamType.Blue,
			ETeamType.Blue => ETeamType.Red,
			_ => ETeamType.None
		};
	}
}
