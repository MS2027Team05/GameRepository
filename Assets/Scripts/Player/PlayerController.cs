
using System;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// プレイヤー全体の「状態管理(ステート)」と「各専門モジュールへの命令ルーティング」を担当するクラス。
/// 自ら物理計算や描画は行わず、インターフェース経由で各モジュールに委託します。
/// </summary>

public partial class PlayerController : NetworkBehaviour, IPlayerRespawnHandler, IPlayerFacingSource
{
	[Header("自端末専用オブジェクト")]
	[FormerlySerializedAs("playerCameraObject")]
	[Tooltip("Owner本人が使用するカメラ用GameObjectです。")]
	[SerializeField] private GameObject m_PlayerCameraObject;
	[FormerlySerializedAs("inputReceiver")]
	[Tooltip("プレイヤーの入力を受け取るコンポーネントです。未設定時は同じオブジェクトから取得します。")]
	[SerializeField] private PlayerInputReceiver m_InputReceiver;
	[FormerlySerializedAs("CinemachineCameraTransform")]
	[Tooltip("視点補正に利用するCinemachineカメラ用のTransformです。")]
	[SerializeField] private Transform m_CinemachineCameraTransform;

	[Header("新アクションフロー設定")]
	[Tooltip("L1の短押しと長押しを区別する時間です(秒)。0以下ではコード側の代替値を使用します。")]
	[SerializeField] private float m_ShortTapMaxDuration;

	[Header("飛行中デバッグ/検証設定")]
	[Tooltip("オンにすると、サブアクション長押し(チャージ)中は飛行中のWASD着地点シフトを無効化します。")]
	[SerializeField] private bool m_DisableAirShiftDuringSubActionCharge;

	[Header("移動時の電撃エフェクト")]
	[SerializeField] private GameObject m_MovingEffect;
	[SerializeField] private Transform m_StartPoint;
	[SerializeField] private Transform m_EndPoint;

	// 他端末・観戦視点へ移動時エフェクトの稼働状態と終点座標を同期するNetworkVariable
	private readonly NetworkVariable<bool> m_NetIsMovingEffectActive = new NetworkVariable<bool>(
		false,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Owner);

	private readonly NetworkVariable<Vector3> m_NetMovingEffectEndPoint = new NetworkVariable<Vector3>(
		Vector3.zero,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Owner);

	// 終点座標の同期は最大約15Hzに間引き、10cm以上の変化時のみ通知します。
	private const double m_MovingEffectEndPointSendInterval = 0.066d;
	private const float m_MovingEffectEndPointThresholdSq = 0.01f;
	private double m_LastMovingEffectEndPointSentAt = double.NegativeInfinity;

	// 各担当者が実装するインターフェース・コンポーネント参照
	private IGravityMover m_GravityMover;
	private ISurfaceMover m_SurfaceMover;
	private IGroundDetector m_GroundDetector;
	private IAimGuide m_AimGuide;
	private IBallCarrier m_BallCarrier;
	private ICameraEffect m_CameraEffect;
	private ILockOnProvider m_LockOnProvider;
	private IPlayerResource m_PlayerResource;
	private IElectricAction m_ElectricAction;
	private Rigidbody m_MatchRigidbody;
	private NetworkTransform m_NetworkTransform;
	private uint m_RestartSequence;
	private PlayerAnimationController m_AnimationController;
	public bool IsReadyForRestart { get; private set; }

	private PlayerChargeProgress m_ChargeProgressUI;

	// GameSceneUIManagerから受け取る操作補助UI
	private PlayerActionHelpUI m_ActionHelpUI;

	// プレイヤーの各状態(直交する軸ごとに管理し、同時成立時の上書きを防止する)
	public bool IsFalling => m_GravityMover != null && m_GravityMover.IsFalling;
	public bool IsChargingSubAction => m_IsSubActionHeld && !m_IsPassModeTapHeld;
	public bool IsAimHolding => CanPerformActions && !IsStunned && (m_IsSubActionHeld || m_IsMoveActionHeld);
	public bool IsStunned => m_IsStunned;
	public bool IsIdle => !IsFalling && !IsChargingSubAction && !IsStunned;
	public bool IsMatchActionEnabled => m_IsMatchActionEnabled;

	/// <summary>
	/// Owner端末で空中移動(離陸または空中追加移動)が開始された際にClientIdを通知します。
	/// </summary>
	public static event Action<ulong> OnLocalPlayerAirMoveStarted;

	/// <summary>
	/// 任意のプレイヤーがネットワーク上にSpawnされた際に通知します。
	/// </summary>
	public static event Action<PlayerController> OnAnyPlayerNetworkSpawned;


	// 今回の移動中に空中再移動(旧: 移動中エイム)を使用したか
	private bool m_UsedAimMove;
	// 飛行開始から着地完了までのセッション中か(GravityMoverの停止後も着地後処理の1回保証に使用)
	private bool m_IsFlightActive;
	// 特殊移動開始時の課題を保持し、F8や再配置を挟んだ古い着地通知を除外します。
	private uint m_TutorialMoveSequence;
	private int m_TutorialMoveStepIndex = -1;

	// 試合進行によるアクション許可フラグ(カウントダウン中・演出中はfalse)
	private bool m_IsMatchActionEnabled = true;
	// ゴール演出中など入力無効時でも既存の空中移動だけを継続するフラグ
	private bool m_KeepAerialMomentumWhileDisabled;

	// 新フロー: L1サブアクション押下・チャージ管理用フラグ
	private bool m_IsSubActionHeld;
	// R1移動アクションの押下状態
	private bool m_IsMoveActionHeld;
	// Aim終了前の解放を記録し、終了後に一度だけ移動を実行する。
	private bool m_IsMoveActionPending;
	private bool m_HasPendingAirMove;
	private Vector3 m_PendingAirTargetPoint;
	private Vector3 m_PendingAirTargetNormal;
	private Vector3 m_ReleasedMoveAimDirection;
	private Quaternion m_ReleasedMoveAimRotation;

	private bool m_IsChargingElectric;
	private bool m_HasStartedPassCharge;
	private float m_SubActionHoldTimer;

	// パスモード管理
	private bool m_IsPassModeActive = false;

	// パスモード中の2回目の短押しかどうか
	private bool m_IsPassModeTapHeld = false;

	// パスモードの経過時間
	private float m_PassModeTimer = 0.0f;

	// パスモードの制限時間(Inspectorから変更可能)
	[SerializeField] private float m_PassModeDuration = 5.0f;

	// 最後にログを出したロックオン対象
	private GameObject m_LastLoggedPassTarget;


	private void Awake()
	{
		m_MatchRigidbody = GetComponent<Rigidbody>();
		m_NetworkTransform = GetComponent<NetworkTransform>();
		m_AnimationController = GetComponent<PlayerAnimationController>();
		// 各インターフェースおよび演出コンポーネントの取得
		m_GravityMover = GetComponent<IGravityMover>();
		m_SurfaceMover = GetComponent<ISurfaceMover>();
		m_GroundDetector = GetComponent<IGroundDetector>();
		m_AimGuide = GetComponent<IAimGuide>();
		m_BallCarrier = GetComponent<IBallCarrier>();
		m_CameraEffect = GetComponent<ICameraEffect>();
		m_LockOnProvider = GetComponent<ILockOnProvider>();
		m_PlayerResource = GetComponent<IPlayerResource>();
		m_ElectricAction = GetComponent<IElectricAction>();

		if (m_GravityMover == null)
		{
			Debug.LogError("[PlayerController] IGravityMover (GravityMover) が見つかりません。PlayerオブジェクトにGravityMoverをアタッチしてください。");
		}
		if (m_SurfaceMover == null)
		{
			Debug.LogWarning("[PlayerController] ISurfaceMover (PlayerSurfaceMover) が見つかりません。");
		}
		if (m_GroundDetector == null)
		{
			Debug.LogWarning("[PlayerController] IGroundDetector (PlayerGroundDetector) が見つかりません。");
		}
		if (m_AimGuide == null)
		{
			Debug.LogWarning("[PlayerController] IAimGuide (PlayerAimGuide) が見つかりません。");
		}

		if (m_InputReceiver == null)
		{
			m_InputReceiver = GetComponent<PlayerInputReceiver>();
		}
		InitializeBallThrow();
		InitializeRespawnControl();
		if (m_AnimationController != null) m_AnimationController.AnimationMarkerReached += HandleAirMoveLaunchMarker;
	}

	public override void OnNetworkSpawn()
	{
		m_AudioProfile = GetComponent<PlayerNetworkProfile>();
		if (m_InputReceiver == null)
		{
			m_InputReceiver = GetComponent<PlayerInputReceiver>();
		}

		if (m_InputReceiver == null)
		{
			Debug.LogError(
				"[PlayerController] PlayerInputReceiverが見つかりません。"
				+ " Playerにアタッチされているか確認してください。"
			);
		}

		if (!IsOwner)
		{
			if (m_PlayerCameraObject != null)
			{
				m_PlayerCameraObject.SetActive(false);
			}

			m_InputReceiver?.SetInputAllowed(false);
			m_InputReceiver?.SetLookInputAllowed(false);

			// 他プレイヤーのレティクルは表示しない
			m_AimGuide?.SetConstantReticleActive(false);

			// 非Owner(観戦視点・他クライアント)向けに同期済み移動エフェクト状態を購読・初期反映
			m_NetIsMovingEffectActive.OnValueChanged += HandleNetMovingEffectActiveChanged;
			m_NetMovingEffectEndPoint.OnValueChanged += HandleNetMovingEffectEndPointChanged;
			ApplyRemoteMovingEffectState();
			OnAnyPlayerNetworkSpawned?.Invoke(this);
			return;
		}

		if (m_PlayerCameraObject != null)
		{
			m_PlayerCameraObject.SetActive(true);
		}

		// 待機中も周囲を見渡せるよう視点入力はOwner生成時から許可し、移動・アクション入力のみ試合状態に合わせる
		m_InputReceiver?.SetLookInputAllowed(true);
		// コンポーネント自体を有効化するのではなく、入力を許可する
		SetMatchActionEnabled(MatchManager.Instance == null || MatchManager.Instance.MatchState == MatchManager.EMatchState.Playing);

		BindInputEvents();
		PlayerInputReceiver.SetCursorLocked(true);

		if (m_GravityMover != null)
		{
			m_GravityMover.OnLanded += HandleLanded;
		}

		OnAnyPlayerNetworkSpawned?.Invoke(this);
	}

	private void HandleLanded()
	{
		CompleteLanding(m_GravityMover is GravityMover mover ? mover.LastLandingPoint : transform.position);
		if (m_KeepAerialMomentumWhileDisabled)
		{
			m_KeepAerialMomentumWhileDisabled = false;
			RefreshActionAvailability();
		}
	}

	private void CompleteLanding(Vector3 point)
	{
		bool completedTutorialMove = IsOwner && IsSpawned && m_IsFlightActive &&
			m_TutorialMoveStepIndex >= 0 && IsMatchActionEnabled && !IsStunned && !HasPendingAirStun;
		int tutorialMoveStepIndex = m_TutorialMoveStepIndex;
		uint tutorialMoveSequence = m_TutorialMoveSequence;
		m_TutorialMoveStepIndex = -1;
		m_HasPendingAirMove = false;
		if (m_IsFlightActive)
		{
			m_IsFlightActive = false;
			m_IsMoveActionHeld = false;
			m_IsMoveActionPending = false;
			CancelPendingBallThrow();
			CancelActiveSubAction();
			EmitMovementSound(EGameSound.Landing, point);
			m_AnimationController?.PlaySpecialMoveLanding();
			if (CanUpdateMovementPhysics && !IsStunned && !HasPendingAirStun)
				m_SurfaceMover?.BeginLandingMomentum(transform.forward);
			DeactivateMovingEffect();
		}

		m_AimGuide?.EndLandingTracking();
		if (completedTutorialMove)
		{
			MatchManager.Instance?.NotifyLocalTutorialSpecialMoveLanded(tutorialMoveSequence, tutorialMoveStepIndex);
		}
	}

	private void BindInputEvents()
	{
		if (m_InputReceiver == null)
		{
			return;
		}

		// 旧エイム開始・確定・ブレーキ・単独シュート入力は登録しない
		m_InputReceiver.OnViewResetPressed += HandleLegacyViewResetInput;

		// 新アクションフロー
		m_InputReceiver.OnMoveActionPressed += HandleMoveActionPressed;
		m_InputReceiver.OnMoveActionReleased += HandleMoveActionReleased;
		m_InputReceiver.OnSubActionStarted += HandleSubActionStarted;
		m_InputReceiver.OnSubActionReleased += HandleSubActionReleased;
	}

	private void UnbindInputEvents()
	{
		if (m_InputReceiver == null)
		{
			return;
		}

		m_InputReceiver.OnViewResetPressed -= HandleLegacyViewResetInput;

		m_InputReceiver.OnMoveActionPressed -= HandleMoveActionPressed;
		m_InputReceiver.OnMoveActionReleased -= HandleMoveActionReleased;
		m_InputReceiver.OnSubActionStarted -= HandleSubActionStarted;
		m_InputReceiver.OnSubActionReleased -= HandleSubActionReleased;
	}

	private void Update()
	{
		if (!IsOwner)
		{
			if (IsSpawned && (m_SharedCharge.Value != 0 || m_HoldAudible))
			{
				UpdateHoldPlayback(m_SharedCharge.Value != 0, (ESoundAudience)m_SharedCharge.Value);
			}
			if (IsSpawned && m_NetIsMovingEffectActive.Value)
			{
				UpdateRemoteMovingEffectPositions();
			}
			return;
		}

		// 受け身による行動制限中も、空中で減った残り時間だけスタンを開始します。
		UpdatePendingStun();

		if (!CanPerformActions)
		{
			UpdateSurfaceMoveInput();
			if (m_KeepAerialMomentumWhileDisabled && m_IsFlightActive && IsFalling && !IsStunned && m_AimGuide != null)
			{
				UpdateMovingEffectPositions(m_AimGuide.TargetLandingPoint);
			}
			m_ActionHelpUI?.Hide();
			return;
		}

		UpdatePendingMoveAction();
		UpdatePendingBallThrow();

		// 飛行中は移動中エフェクトの始点と終点を現在の座標に更新
		if (m_IsFlightActive && IsFalling && !IsStunned && m_AimGuide != null)
		{
			UpdateMovingEffectPositions(m_AimGuide.TargetLandingPoint);
		}

		// 接地状態のまま飛行セッションが継続していた場合は着地処理を補完する
		if (m_IsFlightActive &&
			m_GroundDetector != null &&
			m_GroundDetector.IsGrounded &&
			!IsFalling)
		{
			CompleteLanding(m_GroundDetector is PlayerGroundDetector ground ? ground.LastDetectedPoint : transform.position);
		}

		// 非飛行時は移動中エフェクトを非表示にする
		if (!m_IsFlightActive && !IsFalling)
		{
			DeactivateMovingEffect();
		}

		// 新アクションフローのみを更新する
		UpdateReworkedFlow();
		UpdateActionAudio();

		UpdateSurfaceMoveInput();
	}

	/// <summary>
	/// 行動制限とは別に地上移動入力を反映し、受け身中も加減速を継続します。
	/// </summary>
	private void UpdateSurfaceMoveInput()
	{
		if (m_SurfaceMover != null && m_InputReceiver != null)
		{
			bool suppressSurfaceMove =
				!CanUpdateMovementPhysics ||
				IsStunned ||
				(m_AimGuide != null && m_AimGuide.IsTakingOff);
			if (suppressSurfaceMove) m_SurfaceMover.CancelLandingMomentum();

			Vector2 moveInput = suppressSurfaceMove
				? Vector2.zero
				: m_InputReceiver.MoveInput;

			Transform camTransform = Camera.main != null
				? Camera.main.transform
				: (m_PlayerCameraObject != null
					? m_PlayerCameraObject.transform
					: transform);

			m_SurfaceMover.SetMoveInput(moveInput, camTransform);
		}
	}

	private void FixedUpdate()
	{
		if (!IsOwner || !CanUpdateMovementPhysics)
		{
			return;
		}

		bool isGroundedLocomotionState = !IsFalling && !IsStunned;

		// 地上待機・歩行中は接地検知および地上移動物理処理を実行(予備浮上中は除外)
		if (isGroundedLocomotionState && (m_AimGuide == null || !m_AimGuide.IsTakingOff))
		{
			if (m_GroundDetector != null && m_SurfaceMover != null)
			{
				m_GroundDetector.DetectGround(m_SurfaceMover.CurrentMoveDirection, m_SurfaceMover.CurrentPlaneSpeed);
				m_SurfaceMover.UpdateSurfaceMovement();
			}
		}
	}

	/// <summary>
	/// 新アクションフロー有効時の毎フレーム更新処理(常時レティクル・サブアクション長押し・飛行中着地点シフト)。
	/// </summary>
	private void UpdateReworkedFlow()
	{
		if (m_AimGuide != null)
		{
			bool canShowReticle = CanPerformActions && !IsStunned;
			m_AimGuide.SetConstantReticleActive(canShowReticle);

			if (canShowReticle && !m_AimGuide.IsTakingOff)
			{
				m_AimGuide.UpdateConstantReticle(GetAimDirection());
			}
		}

		UpdateReworkedSubAction();
		UpdateActionHelpUI();

		// 飛行中の空中WASD操作による着地点マーカーのシフト更新
		// 検証用フラグ(m_DisableAirShiftDuringSubActionCharge)が有効な場合はサブアクション長押し中のシフトを無効化する
		bool isAirShiftBlockedByCharge = m_DisableAirShiftDuringSubActionCharge && IsChargingSubAction;
		if (IsFalling &&
			!IsStunned &&
			!isAirShiftBlockedByCharge &&
			m_AimGuide != null &&
			m_InputReceiver != null &&
			CanPerformActions)
		{
			Vector2 airMoveInput = m_InputReceiver.MoveInput;
			if (airMoveInput.sqrMagnitude > 0.0001f)
			{
				if (m_AimGuide.TryShiftLandingTarget(
					airMoveInput,
					null,
					out Vector3 shiftedPoint,
					out Vector3 shiftedNormal))
				{
					m_GravityMover.SetFallingTarget(shiftedPoint, shiftedNormal);
				}
			}
		}
	}


	/// <summary>
	/// 新フロー: L1長押し中の電撃チャージおよび追尾パスチャージを更新します。
	/// </summary>
	private void UpdateReworkedSubAction()
	{
		// 電撃チャージを毎フレーム更新
		m_ElectricAction?.UpdateCharge(Time.deltaTime);

		if (!m_IsSubActionHeld)
		{
			return;
		}

		if (!CanPerformActions ||
			IsStunned)
		{
			CancelActiveSubAction();
			return;
		}

		// ボール非所持：電撃チャージ・ロックオン更新
		if (m_IsChargingElectric)
		{
			m_LockOnProvider?.UpdateTargetSearch();
			return;
		}

		// ボール所持確認
		if (m_BallCarrier == null || !m_BallCarrier.HasBall)
		{
			CancelActiveSubAction();
			return;
		}

		// 長押し時間を加算
		m_SubActionHoldTimer += Time.deltaTime;

		float tapThreshold =
			m_ShortTapMaxDuration > 0.0f
			? m_ShortTapMaxDuration
			: 0.2f;

		// 一定時間を超えたら追尾パスチャージ開始
		if (!m_HasStartedPassCharge &&
			m_SubActionHoldTimer >= tapThreshold)
		{
			m_HasStartedPassCharge = true;

			m_LockOnProvider?.SetSearchMode(
				ELockOnSearchMode.BallHolder);

			m_BallCarrier.BeginPassCharge();

			// 追尾パス用のゲージ表示に切り替え
			m_ChargeProgressUI?.SetPassChargeMode(true);
			m_ChargeProgressUI?.SetPassChargeProgress(0.0f);

			Debug.Log("[PlayerController] 追尾パスチャージ開始");
		}

		// 追尾パスチャージ中
		if (m_HasStartedPassCharge)
		{
			m_LockOnProvider?.UpdateTargetSearch();

			m_BallCarrier.UpdatePassCharge(Time.deltaTime);

			// 追尾パスの進捗率を円形ゲージへ反映
			m_ChargeProgressUI?.SetPassChargeProgress(
				m_BallCarrier.PassChargeRatio);

			LogPassLockOnTarget();

			// チャージ完了時のログ
			if (m_BallCarrier.IsPassChargeFull)
			{
				Debug.Log("[PlayerController] 追尾パスチャージ完了！");
			}
		}
	}

	/// <summary>
	/// Aim終了とボタン解放の両方を満たした後、確定した照準方向へ移動します。
	/// 移動先・リソースを検証し、予備浮上または空中追加移動を開始した場合に成功を返します。
	/// </summary>
	private bool ExecuteMoveAction(Vector3 aimDirection)
	{
		if (!CanPerformActions || IsStunned)
		{
			return false;
		}

		// L1長押しチャージ中のR1入力はキャンセル専用として消費し、移動を発火させない
		if (m_IsSubActionHeld || IsChargingSubAction)
		{
			CancelActiveSubAction();
			return false;
		}

		if (m_AimGuide == null || m_AimGuide.IsTakingOff)
		{
			return false;
		}

		// GravityMover.IsFallingで空中か地上かを判定
		bool isAirborne = m_GravityMover != null && m_GravityMover.IsFalling;

		// =====================================================
		// 空中追加移動
		// =====================================================
		if (isAirborne)
		{
			// 既に1回使用済みなら不発
			if (m_UsedAimMove || m_HasPendingAirMove || HasPendingAirStun || m_AnimationController == null)
			{
				return false;
			}

			// 空中追加移動専用の照準判定を行う。
			// 現在追跡中の着地点は、この時点では変更しない。
			if (!m_AimGuide.TryUpdateAdditionalMoveTarget(
				aimDirection,
				out Vector3 airTargetPoint,
				out Vector3 airTargetNormal,
				out _))
			{
				return false;
			}

			// 新しい着地点までの距離からリソース消費量を計算
			float airMoveDistance =
				Vector3.Distance(transform.position, airTargetPoint);

			float airMoveCost = m_PlayerResource != null
				? m_PlayerResource.CalculateMoveCost(airMoveDistance)
				: 0.0f;

			if (m_PlayerResource != null &&
				!m_PlayerResource.CanAfford(airMoveCost))
			{
				EmitMovementSound(EGameSound.LowEnergy);
				return false;
			}

			if (!m_AnimationController.PlaySpecialMoveAirJump()) return false;
			m_PendingAirTargetPoint = airTargetPoint;
			m_PendingAirTargetNormal = airTargetNormal;
			m_HasPendingAirMove = true;
			return true;
		}

		// =====================================================
		// 地上からの通常移動
		// =====================================================

		// 地上では通常のレティクルによる着地点評価を行う
		m_AimGuide.UpdateConstantReticle(aimDirection);

		if (!m_AimGuide.CanFall)
		{
			return false;
		}

		float moveCost = m_PlayerResource != null
			? m_PlayerResource.CalculateMoveCost(m_AimGuide.TargetDistance)
			: 0.0f;

		if (m_PlayerResource != null && !m_PlayerResource.CanAfford(moveCost))
		{
			EmitMovementSound(EGameSound.LowEnergy);
			return false;
		}

		if (m_GravityMover == null || m_AnimationController == null) return false;

		// 着地点は解放時に確定し、飛行方向は浮上完了後の位置から計算します。
		Vector3 groundTargetPoint = m_AimGuide.TargetLandingPoint;
		Vector3 groundTargetNormal = m_AimGuide.TargetLandingNormal;

		RotatePlayerTowardAim(aimDirection);
		m_AnimationController.PlaySpecialMoveJump();

		m_AimGuide.StartGroundTakeoff(() =>
			CompleteGroundTakeoff(groundTargetPoint, groundTargetNormal, moveCost));
		return true;
	}

	/// <summary>
	/// Air JumpのFBX上の100Fで、確定済みの着地点へ空中追加移動を開始します。
	/// </summary>
	private void HandleAirMoveLaunchMarker(EPlayerAnimationChannel channel, EPlayerAnimation animation)
	{
		if (!m_HasPendingAirMove || channel != EPlayerAnimationChannel.SpecialMove || animation != EPlayerAnimation.SpecialMoveAirJump) return;
		m_HasPendingAirMove = false;

		if (!CanPerformActions || IsStunned || HasPendingAirStun || !IsFalling || m_UsedAimMove || m_AimGuide == null) return;
		Vector3 toTarget = m_PendingAirTargetPoint - transform.position;
		if (toTarget.sqrMagnitude <= 0.0001f) return;
		float cost = m_PlayerResource != null ? m_PlayerResource.CalculateMoveCost(toTarget.magnitude) : 0f;
		if (m_PlayerResource != null && !m_PlayerResource.CanAfford(cost))
		{
			EmitMovementSound(EGameSound.LowEnergy);
			return;
		}

		m_GravityMover.SetFallingTarget(m_PendingAirTargetPoint, m_PendingAirTargetNormal);
		if (!m_GravityMover.StartFalling(toTarget.normalized)) return;
		m_UsedAimMove = true;
		m_PlayerResource?.TryConsume(cost);
		m_AimGuide.SetAdditionalMoveAimVisible(false);
		CompleteFallStart(m_PendingAirTargetPoint, m_PendingAirTargetNormal);
	}

	/// <summary>
	/// Jump中の予備浮上を終えた位置から飛行を開始し、表示をFallへ切り替えます。
	/// </summary>
	private void CompleteGroundTakeoff(Vector3 targetPoint, Vector3 targetNormal, float moveCost)
	{
		if (!CanPerformActions || IsStunned ||
			m_GravityMover == null || m_AimGuide == null)
		{
			CancelGroundMoveAction();
			return;
		}

		if (m_PlayerResource != null && !m_PlayerResource.CanAfford(moveCost))
		{
			EmitMovementSound(EGameSound.LowEnergy);
			CancelGroundMoveAction();
			return;
		}

		Vector3 toTarget = targetPoint - transform.position;
		Vector3 launchDirection = toTarget.sqrMagnitude > 0.001f
			? toTarget.normalized
			: m_AimGuide.AimMoveDirection;

		if (launchDirection.sqrMagnitude <= 0.0001f)
		{
			CancelGroundMoveAction();
			return;
		}
		m_GravityMover.SetFallingTarget(targetPoint, targetNormal);
		if (!m_GravityMover.StartFalling(launchDirection))
		{
			CancelGroundMoveAction();
			return;
		}

		m_PlayerResource?.TryConsume(moveCost);
		m_UsedAimMove = false;
		m_AimGuide.SetAdditionalMoveAimVisible(true);
		m_AnimationController?.PlaySpecialMoveFall();
		CompleteFallStart(targetPoint, targetNormal);
	}

	private void CancelGroundMoveAction()
	{
		m_AimGuide?.CancelGroundTakeoff();
		CancelPendingMoveAction(false);
	}

	/// <summary>
	/// R1押下時の処理。
	/// この時点では移動を発動せず、プレイヤーとテンタクルのAimを開始します。
	/// </summary>
	private void HandleMoveActionPressed()
	{
		if (!CanPerformActions ||
			IsStunned)
		{
			return;
		}

		// L1チャージ中のR1入力はキャンセル専用
		if (m_IsSubActionHeld ||
			IsChargingSubAction)
		{
			CancelActiveSubAction();
			return;
		}

		if (m_AnimationController != null && m_AnimationController.IsAcquisitionBusy) return;
		if (m_AimGuide == null || m_AimGuide.IsTakingOff || m_IsMoveActionHeld || m_IsMoveActionPending || m_HasPendingAirMove)
		{
			return;
		}

		if (m_GravityMover != null && m_GravityMover.IsFalling && m_UsedAimMove) return;
		if (m_AnimationController == null || !m_AnimationController.BeginSpecialMoveAim(IsFalling)) return;
		m_IsMoveActionHeld = true;
		m_MoveSoundHoldStarted = Time.unscaledTimeAsDouble;
	}

	/// <summary>
	/// R1解放時の処理。
	/// Aim終了前なら解放を予約し、完了後に移動処理を実行します。
	/// </summary>
	private void HandleMoveActionReleased()
	{
		if (!m_IsMoveActionHeld)
		{
			return;
		}

		m_IsMoveActionHeld = false;

		if (!CanPerformActions ||
			IsStunned)
		{
			m_AnimationController?.CancelSpecialMoveAnimation();
			return;
		}

		if (m_IsSubActionHeld ||
			IsChargingSubAction)
		{
			m_AnimationController?.CancelSpecialMoveAnimation();
			return;
		}

		m_ReleasedMoveAimRotation = GetAimRotation();
		m_ReleasedMoveAimDirection = m_ReleasedMoveAimRotation * Vector3.forward;
		m_IsMoveActionPending = true;
		UpdateActionAudio();
		UpdatePendingMoveAction();
	}

	private void UpdatePendingMoveAction()
	{
		if (!m_IsMoveActionPending) return;
		if (!CanPerformActions || IsStunned || m_IsSubActionHeld)
		{
			CancelPendingMoveAction();
			return;
		}
		if (m_AnimationController != null && !m_AnimationController.IsSpecialMoveAimComplete) return;

		m_IsMoveActionPending = false;
		if (!ExecuteMoveAction(m_ReleasedMoveAimDirection))
		{
			CancelPendingMoveAction();
		}
	}

	private void CancelPendingMoveAction(bool resumeFlight = true)
	{
		m_IsMoveActionHeld = false;
		m_IsMoveActionPending = false;
		m_HasPendingAirMove = false;
		if (resumeFlight && m_GravityMover != null && m_GravityMover.IsFalling)
		{
			m_AnimationController?.PlaySpecialMoveFall();
		}
		else
		{
			m_AnimationController?.CancelSpecialMoveAnimation();
		}
	}

	private void CompleteFallStart(Vector3 targetPoint, Vector3 targetNormal)
	{
		m_IsFlightActive = true;
		ActivateMovingEffect(targetPoint);
		m_AimGuide?.BeginLandingTracking(targetPoint, targetNormal);
		m_CameraEffect?.PlayFallEffect();
		if (IsOwner)
		{
			m_TutorialMoveStepIndex = -1;
			MatchManager match = MatchManager.Instance;
			if (match != null)
			{
				match.TryCaptureLocalTutorialSpecialMove(out m_TutorialMoveSequence, out m_TutorialMoveStepIndex);
			}
			EmitMovementSound(EGameSound.SpecialMove);
			OnLocalPlayerAirMoveStarted?.Invoke(OwnerClientId);
		}
	}

	private void ActivateMovingEffect(Vector3 targetPoint)
	{
		if (m_MovingEffect != null)
		{
			m_MovingEffect.SetActive(true);
		}
		UpdateLocalMovingEffectPositions(targetPoint);

		if (IsSpawned && IsOwner)
		{
			m_NetMovingEffectEndPoint.Value = targetPoint;
			m_LastMovingEffectEndPointSentAt = Time.unscaledTimeAsDouble;
			if (!m_NetIsMovingEffectActive.Value)
			{
				m_NetIsMovingEffectActive.Value = true;
			}
		}
	}

	private void UpdateMovingEffectPositions(Vector3 targetPoint)
	{
		UpdateLocalMovingEffectPositions(targetPoint);

		if (!IsSpawned || !IsOwner)
		{
			return;
		}

		double now = Time.unscaledTimeAsDouble;
		if (now - m_LastMovingEffectEndPointSentAt < m_MovingEffectEndPointSendInterval)
		{
			return;
		}

		if ((m_NetMovingEffectEndPoint.Value - targetPoint).sqrMagnitude > m_MovingEffectEndPointThresholdSq)
		{
			m_NetMovingEffectEndPoint.Value = targetPoint;
			m_LastMovingEffectEndPointSentAt = now;
		}
	}

	private void UpdateLocalMovingEffectPositions(Vector3 targetPoint)
	{
		if (m_StartPoint != null)
		{
			m_StartPoint.position = transform.position;
		}
		if (m_EndPoint != null)
		{
			m_EndPoint.position = targetPoint;
		}
	}

	private void DeactivateMovingEffect()
	{
		if (m_MovingEffect != null)
		{
			m_MovingEffect.SetActive(false);
		}

		m_LastMovingEffectEndPointSentAt = double.NegativeInfinity;
		if (IsSpawned && IsOwner && m_NetIsMovingEffectActive.Value)
		{
			m_NetIsMovingEffectActive.Value = false;
		}
	}

	private void HandleNetMovingEffectActiveChanged(bool previousValue, bool newValue)
	{
		if (IsOwner)
		{
			return;
		}

		ApplyRemoteMovingEffectState();
	}

	private void HandleNetMovingEffectEndPointChanged(Vector3 previousValue, Vector3 newValue)
	{
		if (IsOwner || !m_NetIsMovingEffectActive.Value)
		{
			return;
		}

		UpdateRemoteMovingEffectPositions();
	}

	private bool m_IsTutorialPresentationHidden;

	internal void SetTutorialPresentationHidden(bool hidden)
	{
		if (m_IsTutorialPresentationHidden == hidden) return;
		m_IsTutorialPresentationHidden = hidden;
		if (hidden) StopActionAudio();
		if (IsSpawned && !IsOwner) ApplyRemoteMovingEffectState();
	}

	private void ApplyRemoteMovingEffectState()
	{
		bool isActive = m_NetIsMovingEffectActive.Value && !m_IsTutorialPresentationHidden &&
			!(MatchManager.Instance != null && MatchManager.Instance.ShouldHideTutorialPlayer(OwnerClientId));
		if (m_MovingEffect != null && m_MovingEffect.activeSelf != isActive)
		{
			m_MovingEffect.SetActive(isActive);
		}

		if (isActive)
		{
			UpdateRemoteMovingEffectPositions();
		}
	}

	private void UpdateRemoteMovingEffectPositions()
	{
		if (m_StartPoint != null)
		{
			m_StartPoint.position = transform.position;
		}
		if (m_EndPoint != null)
		{
			m_EndPoint.position = m_NetMovingEffectEndPoint.Value;
		}
	}

	private void CancelAllActiveActionsAndEffects(bool preserveFlightState = false)
	{
		CancelBallAcquisition();
		CancelPendingBallThrow();
		if (!preserveFlightState)
		{
			m_IsFlightActive = false;
			m_TutorialMoveStepIndex = -1;
		}
		CancelPendingMoveAction(false);

		if (m_IsPassModeActive)
		{
			CancelPassMode();
		}

		CancelActiveSubAction();
		m_AimGuide?.CancelGroundTakeoff();
		if (!preserveFlightState)
		{
			m_AimGuide?.EndLandingTracking();
			DeactivateMovingEffect();
		}
	}

	/// <summary>
	/// 新フロー: L1(左クリック)押下開始時の処理。
	/// ボール所持時は単押し/長押し判定を開始し、非所持時は電撃チャージを開始します。
	/// </summary>
	private void HandleSubActionStarted()
	{
		if (!CanPerformActions ||
			IsStunned ||
			(m_AnimationController != null && m_AnimationController.IsAcquisitionBusy) ||
			(m_AnimationController != null && m_AnimationController.IsThrowPlaying) ||
			(m_AimGuide != null && m_AimGuide.IsTakingOff))
		{
			return;
		}

		if (m_IsSubActionHeld)
		{
			return;
		}

		if (m_IsMoveActionHeld || m_IsMoveActionPending || m_HasPendingAirMove) CancelPendingMoveAction();

		// パスモード中の左クリックは、パス実行用の短押しとして扱う
		if (m_IsPassModeActive)
		{
			m_IsSubActionHeld = true;
			m_IsPassModeTapHeld = true;

			Debug.Log("[PassMode] 2回目の左クリック押下");

			return;
		}

		bool hasBall = m_BallCarrier != null && m_BallCarrier.HasBall;
		if (hasBall)
		{
			if (m_AnimationController == null || !m_AnimationController.BeginThrowSet()) return;
			m_IsSubActionHeld = true;
			m_IsChargingElectric = false;
			m_HasStartedPassCharge = false;
			m_SubActionHoldTimer = 0.0f;
			return;
		}

		// 非所持時: 電撃コンポーネントがない間はチャージ状態へ移行しない。
		if (m_ElectricAction == null || m_PlayerResource == null)
		{
			return;
		}

		if (!m_PlayerResource.CanAfford(m_ElectricAction.RequiredCost))
		{
			EmitMovementSound(EGameSound.LowEnergy);
			return;
		}

		m_IsSubActionHeld = true;
		m_IsChargingElectric = true;
		m_HasStartedPassCharge = false;
		m_SubActionHoldTimer = 0.0f;

		m_LockOnProvider?.SetSearchMode(ELockOnSearchMode.NonBallHolder);
		m_ElectricAction?.BeginCharge();
	}

	/// <summary>
	/// 新フロー: L1(左クリック)離し時の処理。
	/// 単押しパス、長押し追尾パス発射、または電撃発射を確定します。
	/// </summary>
	private void HandleSubActionReleased()
	{
		if (!m_IsSubActionHeld) return;

		bool wasChargingElectric = m_IsChargingElectric;
		bool hadStartedPassCharge = m_HasStartedPassCharge;

		bool passChargeFull =
			m_BallCarrier != null &&
			m_BallCarrier.IsPassChargeFull;

		bool isAllyTarget =
			m_LockOnProvider != null &&
			m_LockOnProvider.HasValidTarget &&
			m_LockOnProvider.CurrentTargetType ==
			ELockOnTargetType.AllyPlayer;

		GameObject passTarget =
			isAllyTarget
			? m_LockOnProvider.CurrentTargetObject
			: null;

		// チャージ状態を解除
		m_IsSubActionHeld = false;
		m_IsChargingElectric = false;
		m_HasStartedPassCharge = false;
		m_SubActionHoldTimer = 0.0f;

		m_LastLoggedPassTarget = null;

		// 電撃アクション
		if (wasChargingElectric)
		{
			float cost =
				m_ElectricAction != null
				? m_ElectricAction.RequiredCost
				: float.PositiveInfinity;

			if (m_PlayerResource != null &&
				m_PlayerResource.CanAfford(cost) &&
				m_ElectricAction != null &&
				m_ElectricAction.TryReleaseAndFire())
			{
				EmitMovementSound(EGameSound.Discharge);
				m_PlayerResource.TryConsume(cost);
			}
			else
			{
				if (m_PlayerResource != null && m_ElectricAction != null && !m_PlayerResource.CanAfford(cost))
				{
					EmitMovementSound(EGameSound.LowEnergy);
				}
				m_ElectricAction?.CancelCharge();
			}

			m_LockOnProvider?.SetSearchMode(
				ELockOnSearchMode.None);

			UpdateActionHelpUI();
			return;
		}

		// 追尾パス発射条件
		if (hadStartedPassCharge &&
			passChargeFull &&
			isAllyTarget &&
			passTarget != null &&
			m_BallCarrier != null &&
			m_BallCarrier.HasBall)
		{
			Debug.Log(
				"[PlayerController] チャージ満タン・味方ロックオン。追尾パス発射");

			QueueBallThrow(passTarget);
		}
		// 上記以外は通常投げ
		else if (m_BallCarrier != null &&
				 m_BallCarrier.HasBall)
		{
			Debug.Log(
				"[PlayerController] 通常投げ実行 (ロックオンなし/チャージ不足)");

			QueueBallThrow(null);
		}

		// チャージ・ロックオン状態の後処理
		m_BallCarrier?.CancelPassCharge();

		// 追尾パス表示を終了し、電撃ゲージ表示へ戻す
		m_ChargeProgressUI?.SetPassChargeMode(false);

		m_LockOnProvider?.SetSearchMode(
			ELockOnSearchMode.None);

		UpdateActionHelpUI();
	}

	/// <summary>
	/// パスモードとロックオンを解除します。
	/// </summary>
	private void CancelPassMode()
	{
		m_IsPassModeActive = false;
		m_IsPassModeTapHeld = false;
		m_PassModeTimer = 0.0f;

		m_HasStartedPassCharge = false;

		m_BallCarrier?.CancelPassCharge();

		// 追尾パスゲージ表示を解除
		m_ChargeProgressUI?.SetPassChargeMode(false);

		m_LastLoggedPassTarget = null;

		// ロックオン解除
		m_LockOnProvider?.SetSearchMode(ELockOnSearchMode.None);

		Debug.Log("[PlayerController] パスモード解除");
	}

	/// <summary>
	/// 進行中のサブアクション(電撃チャージ・追尾パスチャージ)をキャンセルし状態を復元します。
	/// </summary>
	private void CancelActiveSubAction()
	{
		if (!m_IsSubActionHeld)
		{
			return;
		}

		m_IsSubActionHeld = false;
		CancelPendingBallThrow();
		m_IsChargingElectric = false;
		m_HasStartedPassCharge = false;
		m_SubActionHoldTimer = 0.0f;

		m_ElectricAction?.CancelCharge();
		m_BallCarrier?.CancelPassCharge();
		m_ChargeProgressUI?.SetPassChargeMode(false);

		m_LockOnProvider?.SetSearchMode(
			ELockOnSearchMode.None);

		UpdateActionHelpUI();
	}

	/// <summary>
	/// パスモード中のロックオン対象を確認し、対象が変わった場合にログを出します。
	/// </summary>
	private void LogPassLockOnTarget()
	{
		if (m_LockOnProvider == null ||
			!m_LockOnProvider.HasValidTarget)
		{
			return;
		}

		GameObject target = m_LockOnProvider.CurrentTargetObject;

		if (target == null)
		{
			return;
		}

		// 同じ対象へのログの連続出力を防止
		if (m_LastLoggedPassTarget == target)
		{
			return;
		}

		m_LastLoggedPassTarget = target;

		Debug.Log(
			$"[PassMode] ロックオン成功！ 対象：{target.name} / 種類：{m_LockOnProvider.CurrentTargetType}",
			this
		);
	}

	/// <summary>
	/// 現在の立ち面に沿って、プレイヤーを照準方向へ回転させます。
	/// 床・壁・斜面のいずれでも、立ち面の法線を軸に回転します。
	/// </summary>
	private void RotatePlayerTowardAim(Vector3 aimDirection)
	{
		// 現在立っている面の法線を取得
		Vector3 surfaceNormal = (m_GroundDetector != null && m_GroundDetector.CurrentGroundNormal.sqrMagnitude > 0.001f)
			? m_GroundDetector.CurrentGroundNormal
			: transform.up;

		surfaceNormal.Normalize();

		// 照準方向を立ち面に沿う平面へ投影
		Vector3 projectedAim = Vector3.ProjectOnPlane(
			aimDirection,
			surfaceNormal
		);

		// 照準が立ち面に対してほぼ垂直なら回転しない
		if (projectedAim.sqrMagnitude < 0.001f)
		{
			return;
		}

		// 現在のプレイヤーの正面方向も、同じ平面へ投影
		Vector3 projectedForward = Vector3.ProjectOnPlane(
			transform.forward,
			surfaceNormal
		);

		// 現在の正面方向が取得できない場合は回転しない
		if (projectedForward.sqrMagnitude < 0.001f)
		{
			return;
		}

		projectedAim.Normalize();
		projectedForward.Normalize();

		// 立ち面の法線を軸に、現在の正面から照準方向までの角度を取得
		float angle = Vector3.SignedAngle(
			projectedForward,
			projectedAim,
			surfaceNormal
		);

		// 立ち面の法線を軸として回転
		Quaternion targetRotation =
			Quaternion.AngleAxis(angle, surfaceNormal) * transform.rotation;

		// 滑らかに回転
		transform.rotation = Quaternion.Slerp(
			transform.rotation,
			targetRotation,
			Time.deltaTime * 100.0f
		);
	}

	/// <summary>
	/// 照準・落下・シュートの基準となるカメラの正面向きを取得します。
	/// </summary>
	private Vector3 GetAimDirection()
	{
		return GetAimRotation() * Vector3.forward;
	}

	// --- 旧フロー互換および状態遷移ロジック ---

	private void HandleLegacyViewResetInput()
	{
		HandleViewReset();
	}

	/// <summary>
	/// Rキーによる視点リセット処理(キー割当除外後もメソッドとして保持)。
	/// </summary>
	private void HandleViewReset()
	{
		// [デバッグ用]
		// 現在の各状態を確認
		Debug.Log($"[ViewReset] 現在の状態 IsFalling={IsFalling}, IsChargingSubAction={IsChargingSubAction}, IsStunned={IsStunned}");

		// GravityMoverがなければ処理しない
		if (m_GravityMover == null)
		{
			return;
		}

		// スタン中またはサブアクションチャージ中はリセットしない
		if (IsStunned || IsChargingSubAction)
		{
			return;
		}

		// 飛行中または未接地の場合はリセットしない
		if (IsFalling || m_GroundDetector == null || !m_GroundDetector.IsGrounded)
		{
			Debug.Log("[ViewReset] 移動中または未接地のためリセットを中止しました。");
			return;
		}

		// カメラ制御スクリプトを取得
		PlayerCameraEffect cameraEffect =
			GetComponent<PlayerCameraEffect>();

		if (cameraEffect == null)
		{
			Debug.LogWarning("[ViewReset] PlayerCameraEffect が見つかりません。");
			return;
		}

		// 視点をプレイヤーの前方向にリセット
		cameraEffect.ResetView();

		Debug.Log("[ViewReset] 視点リセットを実行しました。");
	}

	/// <summary>
	/// GameSceneUIManagerから操作補助UIを受け取ります。
	/// </summary>
	public void SetActionHelpUI(PlayerActionHelpUI actionHelpUI)
	{
		m_ActionHelpUI = actionHelpUI;

		// 現在の状態をUIへ反映
		UpdateActionHelpUI();
	}

	/// <summary>
	/// GameSceneUIManagerからチャージ進捗UIを受け取ります。
	/// </summary>
	public void SetChargeProgressUI(PlayerChargeProgress chargeProgressUI)
	{
		m_ChargeProgressUI = chargeProgressUI;

		// 現在のチャージ状態を初期化
		m_ChargeProgressUI?.ResetProgress();
	}

	// --- 外部モジュール・通信連携用メソッド ---

	/// <summary>
	/// Host側から対象プレイヤーのOwnerへ指定座標への復帰・再配置を指示するRPC。
	/// </summary>
	/// <param name="position">復帰先のワールド座標</param>
	/// <param name="rotation">復帰先のワールド回転</param>
	[Rpc(SendTo.Owner)]
	public void RespawnOwnerRpc(Vector3 position, Quaternion rotation)
	{
		Respawn(position, rotation);
	}

	/// <summary>
	/// 再配置要求を識別し、対象Ownerからの完了応答を待ちます。
	/// </summary>
	public void PrepareForRestart(Vector3 position, Quaternion rotation, bool preserveCameraOrientation = false)
	{
		PreparePlacement(position, rotation, preserveCameraOrientation, -1);
	}

	/// <summary>
	/// チュートリアル用の再配置要求。課題番号をOwnerへ同時に伝えます。
	/// </summary>
	internal void PrepareForTutorialStep(Vector3 position, Quaternion rotation, int stepIndex, bool forceRespawn)
	{
		PreparePlacement(position, rotation, false, stepIndex, forceRespawn);
	}

	private void PreparePlacement(Vector3 position, Quaternion rotation, bool preserveCameraOrientation, int tutorialStepIndex, bool forceRespawn = true)
	{
		if (!IsServer || !IsSpawned) return;
		IsReadyForRestart = false;
		m_RestartSequence++;
		PrepareForRestartOwnerRpc(position, rotation, m_RestartSequence, preserveCameraOrientation, tutorialStepIndex, forceRespawn);
	}

	[Rpc(SendTo.Owner)]
	private void PrepareForRestartOwnerRpc(Vector3 position, Quaternion rotation, uint sequence, bool preserveCameraOrientation, int tutorialStepIndex, bool forceRespawn)
	{
		// Ownerの現在位置で判定し、新しい範囲を同じRPCで反映します。
		if (TryGetComponent(out PlayerOutOfBoundsRespawner outOfBounds))
		{
			outOfBounds.SetTutorialStepIndex(tutorialStepIndex);
		}

		MatchManager match = MatchManager.Instance;
		if (!forceRespawn && tutorialStepIndex >= 0 && match != null &&
			match.TryGetTutorialStep(tutorialStepIndex, out TutorialStep step) &&
			step.Contains(transform.position))
		{
			// 範囲内では移動、カメラ、リソースを一切初期化しません。
			ConfirmRestartServerRpc(sequence);
			return;
		}

		SetMatchActionEnabled(false);
		if (tutorialStepIndex >= 0)
		{
			RespawnForTutorialStep(tutorialStepIndex, position, rotation);
		}
		else
		{
			Respawn(position, rotation, preserveCameraOrientation);
		}
		m_PlayerResource?.ResetToFull();
		ConfirmRestartServerRpc(sequence);
	}

	[Rpc(SendTo.Server)]
	private void ConfirmRestartServerRpc(uint sequence, RpcParams rpcParams = default)
	{
		// 過去の要求の応答や、別プレイヤーからの通知を採用しません。
		if (rpcParams.Receive.SenderClientId == OwnerClientId && sequence == m_RestartSequence)
		{
			IsReadyForRestart = true;
		}
	}

	/// <summary>
	/// Host側の試合進行管理(GameManager等)からプレイヤーの行動許可・制限を切り替えるRPC。
	/// </summary>
	/// <param name="actionEnabled">行動を許可する場合はtrue</param>
	[Rpc(SendTo.Owner)]
	public void SetMatchActionEnabledOwnerRpc(bool actionEnabled, bool keepAerialMomentum)
	{
		SetMatchActionEnabled(actionEnabled, keepAerialMomentum);
	}

	private void SetMatchActionEnabled(bool actionEnabled, bool keepAerialMomentum = false)
	{
		if (!IsOwner) return;
		m_IsMatchActionEnabled = actionEnabled;

		if (!actionEnabled)
		{
			bool keepFlight = keepAerialMomentum && IsFalling && !m_IsStunned;
			m_KeepAerialMomentumWhileDisabled = keepFlight;

			if (!keepFlight)
			{
				StopActionAudio();
			}

			CancelAllActiveActionsAndEffects(preserveFlightState: keepFlight);
			m_AimGuide?.SetConstantReticleActive(false);

			if (!keepFlight)
			{
				// 停止処理が速度を書き込めるよう、一時的に物理制御を戻してから最後に固定します。
				if (m_MatchRigidbody != null)
				{
					m_MatchRigidbody.isKinematic = false;
				}
				m_GravityMover?.StopFalling();
			}

			m_SurfaceMover?.SetMoveInput(Vector2.zero, transform);
		}
		else
		{
			m_KeepAerialMomentumWhileDisabled = false;
		}
		RefreshActionAvailability();
	}

	/// <summary>
	/// 場外へ出たプレイヤーまたは得点後再開時のプレイヤーを指定位置へ復帰させます。
	/// </summary>
	/// <param name="position">復帰先のワールド座標</param>
	/// <param name="rotation">復帰先のワールド回転</param>
	public void Respawn(Vector3 position, Quaternion rotation)
	{
		Respawn(position, rotation, false);
	}

	internal void RespawnForTutorialStep(int stepIndex, Vector3 fallbackPosition, Quaternion fallbackRotation)
	{
		MatchManager match = MatchManager.Instance;
		if (match != null && TryGetComponent(out CapsuleCollider capsule) &&
			match.TryResolveTutorialPlayerSpawn(stepIndex, capsule, out Vector3 position, out Quaternion rotation))
		{
			Respawn(position, rotation, false, true, true);
			return;
		}

		Debug.LogWarning("[PlayerController] チュートリアルの近傍Groundを取得できません。設定されたSpawn Pointを使用します。", this);
		Respawn(fallbackPosition, fallbackRotation, false, false, true);
	}

	private void Respawn(Vector3 position, Quaternion rotation, bool preserveCameraOrientation, bool tutorialGrounded = false, bool tutorialPlacement = false)
	{
		if (!IsOwner)
		{
			return;
		}

		if (m_StunCoroutine != null)
		{
			StopCoroutine(m_StunCoroutine);
			m_StunCoroutine = null;
		}

		ClearPendingStun();
		m_KeepAerialMomentumWhileDisabled = false;

		CancelAllActiveActionsAndEffects();
		(m_BallCarrier as PlayerBallCarrier)?.ResetActionState();
		m_ElectricAction?.ResetCharge();
		m_ChargeProgressUI?.ResetProgress();
		m_LockOnProvider?.SetSearchMode(ELockOnSearchMode.None);

		if (m_AimGuide is PlayerAimGuide playerAimGuide)
		{
			playerAimGuide.ResetAimGuideForRespawn();
		}

		// 復帰後のレティクル表示
		m_AimGuide?.SetConstantReticleActive(CanPerformActions);

		m_GravityMover?.ResetMovement(position, rotation);
		// Rigidbodyの補間と固定解除を待たず、画面上と通信上の位置を即時に反映します。
		transform.SetPositionAndRotation(position, rotation);
		if (m_NetworkTransform != null && m_NetworkTransform.CanCommitToTransform)
		{
			m_NetworkTransform.Teleport(position, rotation, transform.localScale);
		}
		m_IsStunned = false;
		m_UsedAimMove = false;
		m_SurfaceMover?.ResetMovement();
		if (tutorialGrounded && m_GroundDetector is PlayerGroundDetector ground)
		{
			ground.SetLandedNormal(rotation * Vector3.up);
		}
		m_GroundDetector?.DetectGround(Vector3.zero, 0f);
		m_CameraEffect?.ResetForRespawn(position, rotation, preserveCameraOrientation);
		m_AnimationController?.ResetForRespawn();
		if (!CanPerformActions && m_MatchRigidbody != null)
		{
			m_MatchRigidbody.isKinematic = true;
		}
		EmitMovementSound(EGameSound.Respawn, localOnly: tutorialPlacement);
	}

	/// <summary>
	/// ボール所持状態の変化通知を受け取り、速度補正を適用します。
	/// </summary>
	/// <param name="hasBall">ボールを所持している場合はtrue</param>
	public void NotifyBallStateChanged(bool hasBall)
	{
		// 予約投球は正常な射出でも手離れ通知より先に所持を失うため、Hostの結果で判定します。
		if (!hasBall && m_HasPendingBallThrow && !m_PendingBallThrow.m_IsScheduled) CancelPendingBallThrow();
		// サブアクション中にボール状態が変化した場合はチャージをキャンセルした上で速度補正を更新する
		if (m_IsSubActionHeld ||
			IsChargingSubAction)
		{
			CancelActiveSubAction();
		}

		float speedMultiplier = hasBall ? 0.7f : 1.0f;
		m_GravityMover?.SetSpeedMultiplier(speedMultiplier);
		m_SurfaceMover?.SetSpeedMultiplier(speedMultiplier);
	}

	public override void OnNetworkDespawn()
	{
		MatchManager.Instance?.HandleTutorialPlayerDespawned(this);
		StopActionAudio();
		m_LastMovingEffectEndPointSentAt = double.NegativeInfinity;
		m_IsMoveActionHeld = false;
		m_IsMoveActionPending = false;
		m_HasPendingAirMove = false;
		m_HasPendingBallThrow = false;
		m_PendingBallThrow = default;
		m_ThrowFacingRotation = null;
		if (!IsOwner)
		{
			m_NetIsMovingEffectActive.OnValueChanged -= HandleNetMovingEffectActiveChanged;
			m_NetMovingEffectEndPoint.OnValueChanged -= HandleNetMovingEffectEndPointChanged;
			if (m_MovingEffect != null)
			{
				m_MovingEffect.SetActive(false);
			}
			return;
		}

		if (IsOwner)
		{
			if (m_GravityMover != null)
			{
				m_GravityMover.OnLanded -= HandleLanded;
			}
			m_InputReceiver?.SetLookInputAllowed(false);
			m_ActionHelpUI?.Hide();
			UnbindInputEvents();
			PlayerInputReceiver.SetCursorLocked(false);
		}
	}

	public override void OnDestroy()
	{
		if (m_AnimationController != null) m_AnimationController.AnimationMarkerReached -= HandleAirMoveLaunchMarker;
		if (m_AnimationController != null) m_AnimationController.ThrowReleaseReached -= HandleThrowReleaseReached;
		if (m_AnimationController != null) m_AnimationController.RespawnAnimationChanged -= RefreshActionAvailability;
		if (m_AnimationController != null) m_AnimationController.LandingRecoveryChanged -= RefreshActionAvailability;
		if (IsOwner)
		{
			PlayerInputReceiver.SetCursorLocked(false);
		}
		base.OnDestroy();
	}

	/// <summary>
	/// 現在の入力デバイスと行動状態に応じて操作補助UIを更新します。
	/// </summary>
	private void UpdateActionHelpUI()
	{
		if (m_ActionHelpUI == null)
		{
			return;
		}

		bool canShow =
			IsOwner &&
			CanPerformActions &&
			!IsStunned;

		bool hasBall = m_BallCarrier != null && m_BallCarrier.HasBall;
		bool isPassChargeFull =
			hasBall &&
			m_HasStartedPassCharge &&
			m_BallCarrier.IsPassChargeFull;
		bool isAllyTarget =
			m_LockOnProvider != null &&
			m_LockOnProvider.HasValidTarget &&
			m_LockOnProvider.CurrentTargetType == ELockOnTargetType.AllyPlayer;

		bool validElectricTarget =
			m_LockOnProvider != null &&
			m_LockOnProvider.HasValidTarget &&
			(m_LockOnProvider.CurrentTargetType == ELockOnTargetType.Ball ||
			m_LockOnProvider.CurrentTargetType == ELockOnTargetType.EnemyPlayer);
		bool isElectricReady =
			validElectricTarget &&
			m_ElectricAction != null &&
			m_ElectricAction.ChargeRatio >= 1.0f;

		bool isUsingGamepad = m_InputReceiver != null && m_InputReceiver.IsUsingGamepad;

		m_ActionHelpUI.UpdateHelpState(
			canShow,
			m_IsSubActionHeld,
			hasBall,
			isPassChargeFull,
			isAllyTarget,
			m_IsChargingElectric,
			isElectricReady,
			isUsingGamepad);
	}
}
