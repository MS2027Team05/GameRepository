using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 観戦カメラの演出アングル・自動スイッチングを統括するディレクタークラス。
/// 定点俯瞰カメラ、中継風2点フレーミング追従カメラ(天地Vector3.up絶対維持・3D酔い防止)、
/// ゴール前カメラ(シュート接近時・得点演出時の即時割り込み)を自動制御します。
/// </summary>
public class SpectatorCameraDirector : MonoBehaviour
{
	public enum ECameraShotType
	{
		StadiumOverview, // 定点・全体俯瞰
		PlayerFollow,    // プレイヤー・ボール中継風追従
		GoalArea,        // ゴール前・シュート注目
	}

	[Header("制御対象カメラ(未設定時はSpectatorDisplayManagerから取得)")]
	[SerializeField] private Camera m_ManagedCamera;

	[Header("定点カメラアンカー群(未設定時はステージ全体の既定座標から自動生成)")]
	[SerializeField] private Transform[] m_OverviewAnchors;

	[Header("ゴール前カメラアンカー候補(Red / Blue)")]
	[Tooltip("Redチーム得点時のゴールカメラ候補アンカー群(観戦・リプレイで共通使用)。")]
	[SerializeField] private Transform[] m_RedGoalAnchorCandidates;
	[Tooltip("Blueチーム得点時のゴールカメラ候補アンカー群(観戦・リプレイで共通使用)。")]
	[SerializeField] private Transform[] m_BlueGoalAnchorCandidates;

	[Header("スイッチング設定")]
	[Tooltip("通常のカメラ切り替え時の最低維持秒数")]
	[SerializeField] private float m_MinHoldDuration;
	[Tooltip("ゴールカメラへ緊急割り込み切り替えを行うボールとゴールの距離(m)")]
	[SerializeField] private float m_GoalTriggerDistance;
	[Tooltip("追従カメラ時のカメラ移動遅延(SmoothDamp時間)")]
	[SerializeField] private float m_FollowPositionSmoothTime;
	[Tooltip("追従カメラ時の注視点遅延(SmoothDamp時間)")]
	[SerializeField] private float m_LookAtSmoothTime;

	[Header("追従カメラ配置オフセット(ワールド上方向基準)")]
	[SerializeField] private Vector3 m_FollowOffset;
	[SerializeField] private float m_FollowFov;
	[SerializeField] private float m_OverviewFov;
	[SerializeField] private float m_GoalFov;

	[Header("障害物回避設定")]
	[SerializeField] private LayerMask m_ObstacleLayers;
	[SerializeField] private float m_CameraCollisionRadius;

	[Header("俯瞰カメラ動的ズーム設定")]
	[Tooltip("プレイヤー群とボールの広がりがこの半径以下のとき最大接近します(0以下で既定値10m)")]
	[SerializeField] private float m_OverviewCompactSpreadRadius;
	[Tooltip("プレイヤー群とボールの広がりがこの半径以上のとき遠景位置を維持します(0以下で既定値28m)")]
	[SerializeField] private float m_OverviewWideSpreadRadius;
	[Tooltip("俯瞰アンカーからボールへ近づく最大割合(0〜0.85、0以下で既定値0.55)")]
	[SerializeField] private float m_OverviewMaxApproachRatio;
	[Tooltip("俯瞰ズーム時でもボールとの間に維持する最小距離(m、0以下で既定値12m)")]
	[SerializeField] private float m_OverviewMinDistanceToBall;
	[Tooltip("俯瞰ズーム移動のスムージング時間(秒、0以下で既定値0.6秒)")]
	[SerializeField] private float m_OverviewZoomSmoothTime;

	[Header("カメラ切り替え後の回転抑制(3D酔い防止設定)")]
	[Tooltip("カメラ切り替え直後に視点の回転をロックして固定する秒数(0以下で既定値0.6秒)")]
	[SerializeField] private float m_PostCutRotationLockDuration;
	[Tooltip("プレイヤー追従カメラ時、注視点がこの角度(度)以内に収まっている間はカメラ回転を行わない不感帯角度(0以下で既定値6度)")]
	[SerializeField] private float m_FollowRotationDeadZoneAngle;

	[Header("ゴールカメラ・スイッチング安定化(酔い・ちらつき防止)")]
	[Tooltip("ゴールカメラから通常カメラへ戻るためのボールとゴールの離脱距離(m、進入距離以下で自動マージン加算)")]
	[SerializeField] private float m_GoalExitDistance;
	[Tooltip("ボールがゴール進入距離に入ってからゴールカメラへ切り替えるまでの連続滞在待機秒数(秒、0以下で既定値0.45秒)")]
	[SerializeField] private float m_GoalEnterDelay;
	[Tooltip("距離条件でゴールカメラへ切り替わった後、最低限維持する秒数(秒、0以下で既定値2.5秒)")]
	[SerializeField] private float m_GoalMinHoldDuration;
	[Tooltip("距離条件でゴールカメラから離脱した後、再び距離でゴールカメラへ入るまでの待機秒数(秒、0以下で既定値3.0秒)")]
	[SerializeField] private float m_GoalReentryCooldown;
	[Tooltip("距離条件によるゴールカメラへの進入・離脱時の滑らかな補間遷移時間(秒、0以下で既定値0.85秒)")]
	[SerializeField] private float m_GoalTransitionDuration;

	// 現在のショット状態
	public ECameraShotType CurrentShotType { get; private set; } = ECameraShotType.StadiumOverview;
	public string CurrentShotName => CurrentShotType switch
	{
		ECameraShotType.StadiumOverview => "STADIUM CAM",
		ECameraShotType.PlayerFollow => "FOLLOW CAM",
		ECameraShotType.GoalArea => "GOAL CAM",
		_ => "SPECTATOR CAM"
	};

	public Transform CurrentFollowTarget { get; private set; }

	// イベント
	public event Action<ECameraShotType, string> OnCameraShotChanged;

	private const float m_DefaultPostCutRotationLockDuration = 0.6f;
	private const float m_DefaultFollowRotationDeadZoneAngle = 6.0f;
	private const float m_DefaultGoalExitMargin = 8.0f;
	private const float m_DefaultGoalEnterDelay = 0.45f;
	private const float m_DefaultGoalMinHoldDuration = 2.5f;
	private const float m_DefaultGoalReentryCooldown = 3.0f;
	private const float m_DefaultGoalTransitionDuration = 0.85f;

	private float m_CurrentShotTimer;
	private float m_PostCutRotationLockTimer;
	private float m_PlayerScanTimer;
	private bool m_HasAppliedInitialBallFocus;
	private Vector3 m_CurrentFollowVelocity;
	private Vector3 m_CurrentLookAtVelocity;
	private Vector3 m_SmoothedLookAtPoint;
	private Transform m_ActiveOverviewAnchor;
	private Transform m_ActiveGoalAnchor;

	// ゴールカメラ安定化・滑らか補間制御
	private float m_GoalEnterStayTimer;
	private Transform m_PendingGoalAnchor;
	private float m_GoalReentryCooldownTimer;
	private bool m_IsTransitioning;
	private float m_TransitionElapsed;
	private float m_TransitionDuration;
	private Vector3 m_TransitionStartPos;
	private Vector3 m_TransitionStartLookAt;
	private float m_TransitionStartFov;

	// リプレイ上書き制御
	private bool m_IsReplayOverrideActive;
	private ETeamType m_ReplayScoringTeam;
	private Transform m_ReplayBallTarget;
	private Transform m_ReplayAnchorOverride;
	private bool m_IsGoalLookLocked;
	private Vector3 m_InitialGoalLookDirection;
	private bool m_HasInitialGoalLookDirection;

	// キャッシュ参照
	private BallController m_CachedBall;
	private GoalController[] m_CachedGoals;
	private Transform m_AutoRedGoalAnchor;
	private Transform m_AutoBlueGoalAnchor;
	private readonly List<Transform> m_FallbackOverviewPoints = new List<Transform>();
	private readonly List<PlayerNetworkProfile> m_CachedPlayers = new List<PlayerNetworkProfile>();

	private void Awake()
	{
		if (m_ManagedCamera == null)
		{
			m_ManagedCamera = GetComponent<Camera>();
		}
	}

	private void Start()
	{
		EnsureAnchors();
		FindBallIfNeeded();

		if (m_CachedBall != null)
		{
			CurrentFollowTarget = m_CachedBall.transform;
			m_HasAppliedInitialBallFocus = true;
			SwitchShot(ECameraShotType.PlayerFollow, true);
		}
		else
		{
			SwitchShot(ECameraShotType.StadiumOverview, true);
		}
	}

	private void EnsureAnchors()
	{
		// ゴールアンカーが未指定の場合はシーン内のGoalControllerから自動取得
		if (GetPrimaryAnchorOrFallback(ETeamType.Red) == null ||
			GetPrimaryAnchorOrFallback(ETeamType.Blue) == null)
		{
			m_CachedGoals = FindObjectsByType<GoalController>(FindObjectsSortMode.None);
			for (int i = 0; i < m_CachedGoals.Length; i++)
			{
				var goal = m_CachedGoals[i];
				if (goal == null) continue;

				// ゴール奥側から手前を映すアンカーを自動構築
				Vector3 anchorPos = goal.transform.position - (goal.transform.forward * 4.0f) + (Vector3.up * 4.0f);
				var autoObj = new GameObject($"AutoGoalAnchor_{goal.name}");
				autoObj.transform.position = anchorPos;
				autoObj.transform.LookAt(goal.transform.position);

				bool isRed = goal.ScoringTeam == ETeamType.Red ||
					(goal.ScoringTeam == ETeamType.None && goal.name.Contains("Red"));
				if (isRed || GetPrimaryAnchorOrFallback(ETeamType.Red) == null)
				{
					if (GetPrimaryAnchorOrFallback(ETeamType.Red) == null) m_AutoRedGoalAnchor = autoObj.transform;
					else if (GetPrimaryAnchorOrFallback(ETeamType.Blue) == null) m_AutoBlueGoalAnchor = autoObj.transform;
				}
				else if (GetPrimaryAnchorOrFallback(ETeamType.Blue) == null)
				{
					m_AutoBlueGoalAnchor = autoObj.transform;
				}
			}
		}

		// 定点アンカーが空の場合はスタジアム外周・俯瞰の基準点を自動構築
		if (m_OverviewAnchors == null || m_OverviewAnchors.Length == 0)
		{
			CreateFallbackOverviewAnchor("AutoStadiumOverview_CenterHigh", new Vector3(0f, 22f, -28f));
			CreateFallbackOverviewAnchor("AutoStadiumOverview_SideA", new Vector3(-24f, 15f, 0f));
			CreateFallbackOverviewAnchor("AutoStadiumOverview_SideB", new Vector3(24f, 15f, 0f));
			m_OverviewAnchors = m_FallbackOverviewPoints.ToArray();
		}
	}

	private void CreateFallbackOverviewAnchor(string name, Vector3 pos)
	{
		var anchorObj = new GameObject(name);
		anchorObj.transform.position = pos;
		anchorObj.transform.LookAt(Vector3.zero);
		m_FallbackOverviewPoints.Add(anchorObj.transform);
	}

	private void LateUpdate()
	{
		// 観戦カメラが非アクティブな端末、またはオープニングカットシーン中は自動制御しない
		if (m_ManagedCamera == null ||
			!m_ManagedCamera.gameObject.activeInHierarchy ||
			OpeningCutscenePlayer.IsCutsceneActive)
		{
			return;
		}

		if (m_IsReplayOverrideActive)
		{
			CancelTransitionAndGoalTimers();
			Transform replayAnchor = m_ReplayAnchorOverride != null
				? m_ReplayAnchorOverride
				: GetGoalAnchor(m_ReplayScoringTeam);
			if (CurrentShotType != ECameraShotType.GoalArea || m_ActiveGoalAnchor != replayAnchor)
			{
				m_ActiveGoalAnchor = replayAnchor;
				SwitchShot(ECameraShotType.GoalArea, true);
				SnapGoalCameraToAnchor(replayAnchor, m_ReplayBallTarget);
			}
			UpdateGoalShot(replayAnchor, m_ReplayBallTarget);
			return;
		}

		FindBallIfNeeded();

		// 初期配置のボールが後から見つかった場合、開始前・待機段階であれば即座にボール側を映す
		if (!m_HasAppliedInitialBallFocus && m_CachedBall != null)
		{
			m_HasAppliedInitialBallFocus = true;
			if (!m_CachedBall.HasHolder && IsPreKickoffOrResetState())
			{
				CurrentFollowTarget = m_CachedBall.transform;
				SwitchShot(ECameraShotType.PlayerFollow, true);
			}
		}

		m_CurrentShotTimer += Time.deltaTime;
		if (m_PostCutRotationLockTimer > 0f)
		{
			m_PostCutRotationLockTimer = Mathf.Max(0f, m_PostCutRotationLockTimer - Time.deltaTime);
		}
		if (m_GoalReentryCooldownTimer > 0f)
		{
			m_GoalReentryCooldownTimer = Mathf.Max(0f, m_GoalReentryCooldownTimer - Time.deltaTime);
		}
		m_PlayerScanTimer -= Time.deltaTime;

		// 1. 得点演出中(GoalCelebration)は最優先で即時割り込み
		if (TryGetCelebrationGoalAnchor(out Transform celebrationAnchor))
		{
			CancelTransitionAndGoalTimers();
			if (CurrentShotType != ECameraShotType.GoalArea || m_ActiveGoalAnchor != celebrationAnchor)
			{
				m_ActiveGoalAnchor = celebrationAnchor;
				SwitchShot(ECameraShotType.GoalArea, true);
				SnapGoalCameraToAnchor(celebrationAnchor);
			}
			UpdateGoalShot(celebrationAnchor);
			return;
		}

		// 2. 滑らか補間トランジション進行中
		if (m_IsTransitioning)
		{
			UpdateSmoothTransition();
			return;
		}

		// 3. ゴールカメラ滞在中(距離判定での維持・離脱)
		if (CurrentShotType == ECameraShotType.GoalArea)
		{
			if (ShouldExitGoalCameraByDistance())
			{
				StartTransitionOutOfGoalArea();
				return;
			}

			Transform activeAnchor = m_ActiveGoalAnchor != null ? m_ActiveGoalAnchor : GetAnyGoalAnchor();
			UpdateGoalShot(activeAnchor);
			return;
		}

		// 4. 開始直後・リスタート待機中で誰にも持たれていないボールは、遠景ではなくボール側カメラを維持
		if (m_CachedBall != null && !m_CachedBall.HasHolder && IsPreKickoffOrResetState())
		{
			ResetGoalEnterPending();
			if (CurrentShotType != ECameraShotType.PlayerFollow || CurrentFollowTarget != m_CachedBall.transform)
			{
				CurrentFollowTarget = m_CachedBall.transform;
				SwitchShot(ECameraShotType.PlayerFollow, true);
			}
			UpdateFollowShot();
			return;
		}

		// 5. 距離によるゴールカメラ進入判定(連続滞在ディレイ + 再突入クールダウン)
		if (TryBeginGoalShotByDistance())
		{
			return;
		}

		// 6. 通常時の切り替えタイマー評価
		if (m_CurrentShotTimer >= m_MinHoldDuration)
		{
			EvaluateNextShot();
		}

		// 7. 現在のショットに応じたカメラ位置・視線更新
		switch (CurrentShotType)
		{
			case ECameraShotType.StadiumOverview:
				UpdateOverviewShot();
				break;
			case ECameraShotType.PlayerFollow:
				UpdateFollowShot();
				break;
		}
	}

	private void FindBallIfNeeded()
	{
		if (m_CachedBall == null)
		{
			m_CachedBall = FindFirstObjectByType<BallController>();
		}
	}

	private float GetEffectiveGoalExitDistance()
	{
		float triggerDist = Mathf.Max(0f, m_GoalTriggerDistance);
		return m_GoalExitDistance > triggerDist + 0.01f
			? m_GoalExitDistance
			: triggerDist + m_DefaultGoalExitMargin;
	}

	private float GetEffectiveGoalEnterDelay()
	{
		return m_GoalEnterDelay > 0.001f ? m_GoalEnterDelay : m_DefaultGoalEnterDelay;
	}

	private float GetEffectiveGoalMinHoldDuration()
	{
		return m_GoalMinHoldDuration > 0.001f ? m_GoalMinHoldDuration : m_DefaultGoalMinHoldDuration;
	}

	private float GetEffectiveGoalReentryCooldown()
	{
		return m_GoalReentryCooldown > 0.001f ? m_GoalReentryCooldown : m_DefaultGoalReentryCooldown;
	}

	private float GetEffectiveGoalTransitionDuration()
	{
		return m_GoalTransitionDuration > 0.001f ? m_GoalTransitionDuration : m_DefaultGoalTransitionDuration;
	}

	private void ResetGoalEnterPending()
	{
		m_GoalEnterStayTimer = 0f;
		m_PendingGoalAnchor = null;
	}

	private void CancelTransitionAndGoalTimers()
	{
		m_IsTransitioning = false;
		m_TransitionElapsed = 0f;
		m_IsGoalLookLocked = false;
		m_HasInitialGoalLookDirection = false;
		ResetGoalEnterPending();
	}

	private bool TryGetCelebrationGoalAnchor(out Transform goalAnchor)
	{
		goalAnchor = null;
		if (MatchManager.Instance == null || MatchManager.Instance.MatchState != MatchManager.EMatchState.GoalCelebration)
		{
			return false;
		}

		ETeamType scoringTeam = MatchManager.Instance.GoalScoringTeam;
		goalAnchor = GetGoalAnchor(scoringTeam);
		return goalAnchor != null;
	}

	private Transform FindClosestGoalAnchorInRange(float maxDistance)
	{
		if (m_CachedBall == null || maxDistance <= 0f)
		{
			return null;
		}

		Vector3 ballPos = m_CachedBall.transform.position;
		float bestDistSqr = maxDistance * maxDistance;
		Transform closestAnchor = null;

		UpdateClosestGoalAnchor(m_RedGoalAnchorCandidates, ballPos, ref closestAnchor, ref bestDistSqr);
		UpdateClosestGoalAnchor(m_BlueGoalAnchorCandidates, ballPos, ref closestAnchor, ref bestDistSqr);
		UpdateClosestGoalAnchor(m_AutoRedGoalAnchor, ballPos, ref closestAnchor, ref bestDistSqr);
		UpdateClosestGoalAnchor(m_AutoBlueGoalAnchor, ballPos, ref closestAnchor, ref bestDistSqr);

		return closestAnchor;
	}

	private static void UpdateClosestGoalAnchor(Transform[] candidates, Vector3 ballPos, ref Transform closestAnchor, ref float bestDistSqr)
	{
		if (candidates == null)
		{
			return;
		}

		for (int i = 0; i < candidates.Length; i++)
		{
			UpdateClosestGoalAnchor(candidates[i], ballPos, ref closestAnchor, ref bestDistSqr);
		}
	}

	private static void UpdateClosestGoalAnchor(Transform candidate, Vector3 ballPos, ref Transform closestAnchor, ref float bestDistSqr)
	{
		if (candidate == null)
		{
			return;
		}

		float distSqr = (candidate.position - ballPos).sqrMagnitude;
		if (distSqr <= bestDistSqr)
		{
			bestDistSqr = distSqr;
			closestAnchor = candidate;
		}
	}

	private bool TryBeginGoalShotByDistance()
	{
		if (m_GoalReentryCooldownTimer > 0f || m_CachedBall == null)
		{
			ResetGoalEnterPending();
			return false;
		}

		Transform candidateAnchor = FindClosestGoalAnchorInRange(m_GoalTriggerDistance);
		if (candidateAnchor == null)
		{
			ResetGoalEnterPending();
			return false;
		}

		if (m_PendingGoalAnchor != candidateAnchor)
		{
			m_PendingGoalAnchor = candidateAnchor;
			m_GoalEnterStayTimer = 0f;
		}

		m_GoalEnterStayTimer += Time.deltaTime;
		if (m_GoalEnterStayTimer < GetEffectiveGoalEnterDelay())
		{
			return false;
		}

		m_ActiveGoalAnchor = candidateAnchor;
		ResetGoalEnterPending();
		StartSmoothTransition(ECameraShotType.GoalArea, CurrentFollowTarget);
		return true;
	}

	private bool ShouldExitGoalCameraByDistance()
	{
		if (m_CurrentShotTimer < GetEffectiveGoalMinHoldDuration())
		{
			return false;
		}

		if (m_CachedBall == null)
		{
			return true;
		}

		Transform activeAnchor = m_ActiveGoalAnchor != null
			? m_ActiveGoalAnchor
			: GetAnyGoalAnchor();
		if (activeAnchor == null)
		{
			return true;
		}

		float exitDist = GetEffectiveGoalExitDistance();
		float distSqr = (activeAnchor.position - m_CachedBall.transform.position).sqrMagnitude;
		return distSqr > exitDist * exitDist;
	}

	private void StartTransitionOutOfGoalArea()
	{
		m_GoalReentryCooldownTimer = GetEffectiveGoalReentryCooldown();
		ResetGoalEnterPending();

		Transform followTarget = null;
		ECameraShotType nextShot = ECameraShotType.StadiumOverview;

		if (m_CachedBall != null)
		{
			if (m_CachedBall.HasHolder)
			{
				Transform holder = FindBallHolderTransform(m_CachedBall.CurrentHolderId);
				followTarget = holder != null ? holder : m_CachedBall.transform;
			}
			else
			{
				followTarget = m_CachedBall.transform;
			}
			nextShot = ECameraShotType.PlayerFollow;
		}

		StartSmoothTransition(nextShot, followTarget);
	}

	private void StartSmoothTransition(ECameraShotType nextType, Transform followTarget)
	{
		if (m_ManagedCamera == null)
		{
			SwitchShot(nextType, true);
			return;
		}

		m_TransitionStartPos = m_ManagedCamera.transform.position;
		float lookRefDist = Mathf.Max(5.0f, Vector3.Distance(m_TransitionStartPos, m_SmoothedLookAtPoint));
		m_TransitionStartLookAt = m_TransitionStartPos + (m_ManagedCamera.transform.forward * lookRefDist);
		m_TransitionStartFov = m_ManagedCamera.fieldOfView;

		CurrentShotType = nextType;
		CurrentFollowTarget = followTarget;
		m_CurrentShotTimer = 0f;
		m_PostCutRotationLockTimer = 0f;
		m_CurrentFollowVelocity = Vector3.zero;
		m_CurrentLookAtVelocity = Vector3.zero;

		if (nextType == ECameraShotType.StadiumOverview)
		{
			SelectBestOverviewAnchor(snapCamera: false);
		}

		m_IsTransitioning = true;
		m_TransitionElapsed = 0f;
		m_TransitionDuration = GetEffectiveGoalTransitionDuration();

		OnCameraShotChanged?.Invoke(CurrentShotType, CurrentShotName);
	}

	private void UpdateSmoothTransition()
	{
		if (m_ManagedCamera == null)
		{
			m_IsTransitioning = false;
			return;
		}

		m_TransitionElapsed += Time.deltaTime;
		float rawT = m_TransitionDuration > 0.001f ? Mathf.Clamp01(m_TransitionElapsed / m_TransitionDuration) : 1.0f;
		float easedT = rawT * rawT * (3.0f - 2.0f * rawT);

		ComputeTargetPoseForShot(CurrentShotType, out Vector3 targetPos, out Vector3 targetLookAt, out float targetFov);

		Vector3 blendedPos = Vector3.Lerp(m_TransitionStartPos, targetPos, easedT);
		Vector3 blendedLookAt = Vector3.Lerp(m_TransitionStartLookAt, targetLookAt, easedT);
		blendedPos = ResolveSafeCameraPosition(blendedLookAt, blendedPos);

		m_ManagedCamera.transform.position = blendedPos;
		m_ManagedCamera.fieldOfView = Mathf.Lerp(m_TransitionStartFov, targetFov, easedT);
		m_SmoothedLookAtPoint = blendedLookAt;
		ApplyLookAtRotation(blendedLookAt);

		if (rawT >= 1.0f)
		{
			m_IsTransitioning = false;
			m_CurrentFollowVelocity = Vector3.zero;
			m_CurrentLookAtVelocity = Vector3.zero;
		}
	}

	private void ComputeTargetPoseForShot(ECameraShotType shotType, out Vector3 desiredPos, out Vector3 desiredLookAt, out float desiredFov)
	{
		switch (shotType)
		{
			case ECameraShotType.GoalArea:
				{
					Transform anchor = m_ActiveGoalAnchor != null
						? m_ActiveGoalAnchor
						: GetAnyGoalAnchor();
					desiredPos = anchor != null ? anchor.position : m_ManagedCamera.transform.position;
					desiredLookAt = m_CachedBall != null
						? m_CachedBall.transform.position
						: (anchor != null ? anchor.position + anchor.forward * 10f : Vector3.zero);
					desiredFov = m_GoalFov;
					break;
				}
			case ECameraShotType.PlayerFollow:
				{
					Transform target = CurrentFollowTarget != null
						? CurrentFollowTarget
						: (m_CachedBall != null ? m_CachedBall.transform : null);
					if (target == null)
					{
						ComputeOverviewPose(out desiredPos, out desiredLookAt);
						desiredFov = m_OverviewFov;
						break;
					}

					Vector3 targetPos = target.position;
					Vector3 ballPos = m_CachedBall != null ? m_CachedBall.transform.position : targetPos;
					desiredLookAt = (targetPos + ballPos) * 0.5f;
					desiredPos = ResolveSafeCameraPosition(desiredLookAt, targetPos + m_FollowOffset);
					desiredFov = m_FollowFov;
					break;
				}
			case ECameraShotType.StadiumOverview:
			default:
				{
					ComputeOverviewPose(out desiredPos, out desiredLookAt);
					desiredFov = m_OverviewFov;
					break;
				}
		}
	}

	private void ComputeOverviewPose(out Vector3 desiredPos, out Vector3 desiredLookAt)
	{
		desiredLookAt = m_CachedBall != null ? m_CachedBall.transform.position : Vector3.zero;
		Vector3 anchorPos = m_ActiveOverviewAnchor != null
			? m_ActiveOverviewAnchor.position
			: (m_ManagedCamera != null ? m_ManagedCamera.transform.position : Vector3.zero);
		desiredPos = ComputeOverviewTargetPosition(anchorPos, desiredLookAt);
	}

	private void EvaluateNextShot()
	{
		m_CurrentShotTimer = 0f;

		// ボールを誰かが保持している場合は中継追従カメラを優先
		if (m_CachedBall != null && m_CachedBall.HasHolder)
		{
			Transform holderTransform = FindBallHolderTransform(m_CachedBall.CurrentHolderId);
			if (holderTransform != null)
			{
				bool isTargetOrShotChanged = CurrentShotType != ECameraShotType.PlayerFollow || CurrentFollowTarget != holderTransform;
				CurrentFollowTarget = holderTransform;
				if (isTargetOrShotChanged)
				{
					SwitchShot(ECameraShotType.PlayerFollow, true);
				}
				return;
			}
		}

		// ボールがフリー、または定点が一定時間経過した場合は交互に俯瞰/追従へ(常に即時ハードカット切り替え)
		if (CurrentShotType == ECameraShotType.StadiumOverview && m_CachedBall != null)
		{
			CurrentFollowTarget = m_CachedBall.transform;
			SwitchShot(ECameraShotType.PlayerFollow, true);
		}
		else
		{
			SwitchShot(ECameraShotType.StadiumOverview, true);
		}
	}

	private Transform FindBallHolderTransform(ulong clientId)
	{
		if (NetworkManager.Singleton != null && NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out var client))
		{
			if (client.PlayerObject != null)
			{
				return client.PlayerObject.transform;
			}
		}

		var profiles = FindObjectsByType<PlayerNetworkProfile>(FindObjectsSortMode.None);
		for (int i = 0; i < profiles.Length; i++)
		{
			if (profiles[i] != null && profiles[i].OwnerClientId == clientId)
			{
				return profiles[i].transform;
			}
		}

		return null;
	}

	private bool IsPreKickoffOrResetState()
	{
		if (MatchManager.Instance == null)
		{
			return false;
		}

		MatchManager.EMatchState state = MatchManager.Instance.MatchState;
		return state == MatchManager.EMatchState.Waiting ||
			state == MatchManager.EMatchState.Countdown ||
			state == MatchManager.EMatchState.PreparingRestart;
	}

	private void SwitchShot(ECameraShotType nextType, bool instantCut)
	{
		CurrentShotType = nextType;
		m_CurrentShotTimer = 0f;
		m_CurrentFollowVelocity = Vector3.zero;
		m_CurrentLookAtVelocity = Vector3.zero;

		float lockDuration = m_PostCutRotationLockDuration > 0.001f
			? m_PostCutRotationLockDuration
			: m_DefaultPostCutRotationLockDuration;
		m_PostCutRotationLockTimer = lockDuration;

		float targetFov = nextType switch
		{
			ECameraShotType.StadiumOverview => m_OverviewFov,
			ECameraShotType.PlayerFollow => m_FollowFov,
			ECameraShotType.GoalArea => m_GoalFov,
			_ => 60.0f
		};

		if (m_ManagedCamera != null)
		{
			m_ManagedCamera.fieldOfView = targetFov;
		}

		if (nextType == ECameraShotType.StadiumOverview)
		{
			SelectBestOverviewAnchor();
		}
		else if (nextType == ECameraShotType.PlayerFollow && m_ManagedCamera != null)
		{
			SnapFollowCameraToCurrentTarget();
		}
		else if (nextType == ECameraShotType.GoalArea && m_ManagedCamera != null && m_ActiveGoalAnchor != null)
		{
			SnapGoalCameraToAnchor(m_ActiveGoalAnchor, m_IsReplayOverrideActive ? m_ReplayBallTarget : null);
		}

		OnCameraShotChanged?.Invoke(CurrentShotType, CurrentShotName);
	}

	private void SnapGoalCameraToAnchor(Transform anchor, Transform overrideBall = null)
	{
		if (m_ManagedCamera == null || anchor == null)
		{
			return;
		}

		m_IsGoalLookLocked = false;
		m_CurrentFollowVelocity = Vector3.zero;
		m_CurrentLookAtVelocity = Vector3.zero;
		m_ManagedCamera.transform.position = anchor.position;

		Vector3 targetLookAt = overrideBall != null
			? overrideBall.position
			: (m_CachedBall != null ? m_CachedBall.transform.position : anchor.position + anchor.forward * 10f);
		Vector3 lookDir = targetLookAt - anchor.position;
		m_HasInitialGoalLookDirection = lookDir.sqrMagnitude > 0.001f;
		m_InitialGoalLookDirection = m_HasInitialGoalLookDirection ? lookDir.normalized : anchor.forward;
		m_SmoothedLookAtPoint = targetLookAt;
		ApplyLookAtRotation(m_SmoothedLookAtPoint);
	}

	private void SnapFollowCameraToCurrentTarget()
	{
		Transform target = CurrentFollowTarget != null ? CurrentFollowTarget : (m_CachedBall != null ? m_CachedBall.transform : null);
		if (target == null || m_ManagedCamera == null) return;

		Vector3 targetPos = target.position;
		Vector3 ballPos = m_CachedBall != null ? m_CachedBall.transform.position : targetPos;
		Vector3 centerPoint = (targetPos + ballPos) * 0.5f;

		m_SmoothedLookAtPoint = centerPoint;
		m_CurrentFollowVelocity = Vector3.zero;
		m_CurrentLookAtVelocity = Vector3.zero;

		Vector3 desiredCamPos = ResolveSafeCameraPosition(centerPoint, targetPos + m_FollowOffset);
		m_ManagedCamera.transform.position = desiredCamPos;

		ApplyLookAtRotation(m_SmoothedLookAtPoint);
	}

	private void SelectBestOverviewAnchor(bool snapCamera = true)
	{
		if (m_OverviewAnchors == null || m_OverviewAnchors.Length == 0) return;

		Vector3 ballPos = m_CachedBall != null ? m_CachedBall.transform.position : Vector3.zero;
		Transform bestAnchor = m_OverviewAnchors[0];
		float bestDist = float.MaxValue;

		for (int i = 0; i < m_OverviewAnchors.Length; i++)
		{
			var anchor = m_OverviewAnchors[i];
			if (anchor == null) continue;

			float dist = (anchor.position - ballPos).sqrMagnitude;
			if (dist < bestDist)
			{
				bestDist = dist;
				bestAnchor = anchor;
			}
		}

		m_ActiveOverviewAnchor = bestAnchor;

		if (snapCamera && m_ManagedCamera != null && bestAnchor != null)
		{
			m_CurrentFollowVelocity = Vector3.zero;
			m_CurrentLookAtVelocity = Vector3.zero;
			m_ManagedCamera.transform.position = ComputeOverviewTargetPosition(bestAnchor.position, ballPos);
			m_SmoothedLookAtPoint = ballPos;
			ApplyLookAtRotation(m_SmoothedLookAtPoint);
		}
	}

	private void UpdateOverviewShot()
	{
		if (m_ManagedCamera == null) return;

		Vector3 ballPos = m_CachedBall != null ? m_CachedBall.transform.position : Vector3.zero;
		Vector3 anchorPos = m_ActiveOverviewAnchor != null ? m_ActiveOverviewAnchor.position : m_ManagedCamera.transform.position;
		Vector3 desiredCamPos = ComputeOverviewTargetPosition(anchorPos, ballPos);

		float smoothTime = m_OverviewZoomSmoothTime > 0.001f ? m_OverviewZoomSmoothTime : 0.6f;
		m_ManagedCamera.transform.position = Vector3.SmoothDamp(m_ManagedCamera.transform.position, desiredCamPos, ref m_CurrentFollowVelocity, smoothTime);

		m_SmoothedLookAtPoint = Vector3.SmoothDamp(m_SmoothedLookAtPoint, ballPos, ref m_CurrentLookAtVelocity, m_LookAtSmoothTime);

		ApplyLookAtRotation(m_SmoothedLookAtPoint);
	}

	private Vector3 ComputeOverviewTargetPosition(Vector3 anchorPos, Vector3 ballPos)
	{
		float compactRadius = m_OverviewCompactSpreadRadius > 0.01f ? m_OverviewCompactSpreadRadius : 10.0f;
		float wideRadius = m_OverviewWideSpreadRadius > compactRadius + 0.01f ? m_OverviewWideSpreadRadius : Mathf.Max(compactRadius + 10.0f, 28.0f);
		float maxApproachRatio = m_OverviewMaxApproachRatio > 0.01f ? Mathf.Clamp(m_OverviewMaxApproachRatio, 0f, 0.85f) : 0.55f;
		float minDistanceToBall = m_OverviewMinDistanceToBall > 0.01f ? m_OverviewMinDistanceToBall : 12.0f;

		float spreadRadius = CalculatePlayerSpreadRadius(ballPos);
		float compactness = 1f - Mathf.InverseLerp(compactRadius, wideRadius, spreadRadius);

		Vector3 toBall = ballPos - anchorPos;
		float distToBall = toBall.magnitude;
		if (distToBall <= minDistanceToBall || compactness <= 0.001f || maxApproachRatio <= 0.001f)
		{
			return anchorPos;
		}

		float maxAllowedAdvance = Mathf.Max(0f, distToBall - minDistanceToBall);
		float advance = Mathf.Min(distToBall * maxApproachRatio * compactness, maxAllowedAdvance);
		Vector3 desiredPos = anchorPos + (toBall / distToBall) * advance;

		return ResolveSafeCameraPosition(anchorPos, desiredPos);
	}

	private float CalculatePlayerSpreadRadius(Vector3 ballPos)
	{
		RefreshActivePlayersIfNeeded();

		float maxDistSqr = 0f;
		bool hasValidPlayer = false;

		for (int i = 0; i < m_CachedPlayers.Count; i++)
		{
			PlayerNetworkProfile player = m_CachedPlayers[i];
			if (player == null || !player.gameObject.activeInHierarchy || player.Team == ETeamType.Spectator)
			{
				continue;
			}

			hasValidPlayer = true;
			float distSqr = (player.transform.position - ballPos).sqrMagnitude;
			if (distSqr > maxDistSqr)
			{
				maxDistSqr = distSqr;
			}
		}

		return hasValidPlayer ? Mathf.Sqrt(maxDistSqr) : 0f;
	}

	private void RefreshActivePlayersIfNeeded()
	{
		if (m_PlayerScanTimer > 0f && m_CachedPlayers.Count > 0)
		{
			return;
		}

		m_PlayerScanTimer = 0.5f;
		m_CachedPlayers.Clear();

		var profiles = FindObjectsByType<PlayerNetworkProfile>(FindObjectsSortMode.None);
		for (int i = 0; i < profiles.Length; i++)
		{
			if (profiles[i] != null)
			{
				m_CachedPlayers.Add(profiles[i]);
			}
		}
	}

	private Vector3 ResolveSafeCameraPosition(Vector3 origin, Vector3 desiredPos)
	{
		if (m_ObstacleLayers == 0 || m_CameraCollisionRadius <= 0.001f)
		{
			return desiredPos;
		}

		Vector3 castDir = desiredPos - origin;
		float castDist = castDir.magnitude;
		if (castDist > 0.001f)
		{
			castDir /= castDist;
			if (Physics.SphereCast(origin, m_CameraCollisionRadius, castDir, out RaycastHit hit, castDist, m_ObstacleLayers, QueryTriggerInteraction.Ignore))
			{
				return origin + castDir * Mathf.Max(1.0f, hit.distance - 0.2f);
			}
		}

		return desiredPos;
	}

	private void UpdateFollowShot()
	{
		if (m_ManagedCamera == null) return;

		Transform target = CurrentFollowTarget != null ? CurrentFollowTarget : (m_CachedBall != null ? m_CachedBall.transform : null);
		if (target == null)
		{
			UpdateOverviewShot();
			return;
		}

		Vector3 targetPos = target.position;
		Vector3 ballPos = m_CachedBall != null ? m_CachedBall.transform.position : targetPos;

		// 2点フレーミング(対象とボールの中間点)
		Vector3 centerPoint = (targetPos + ballPos) * 0.5f;

		// カメラ理想位置(ワールド上方向・後方への一定オフセット配置。プレイヤー自身の視点回転の影響は受けない)
		Vector3 desiredCamPos = targetPos + m_FollowOffset;

		// 壁めり込み回避(SphereCast)
		desiredCamPos = ResolveSafeCameraPosition(centerPoint, desiredCamPos);

		m_ManagedCamera.transform.position = Vector3.SmoothDamp(
			m_ManagedCamera.transform.position,
			desiredCamPos,
			ref m_CurrentFollowVelocity,
			m_FollowPositionSmoothTime);

		// カメラ切り替え直後の回転ロック時間中は、視点回転を行わず初期アングルを維持して酔いを防止
		if (m_PostCutRotationLockTimer > 0f)
		{
			return;
		}

		// 不感帯(デッドゾーン)判定: 現在のカメラ正面方向と目標注視点の角度差が小さい間は回転を止めて視界を安定化
		Vector3 toCenter = centerPoint - m_ManagedCamera.transform.position;
		if (toCenter.sqrMagnitude > 0.001f)
		{
			float deadZoneAngle = m_FollowRotationDeadZoneAngle > 0.01f
				? m_FollowRotationDeadZoneAngle
				: m_DefaultFollowRotationDeadZoneAngle;
			float currentAngle = Vector3.Angle(m_ManagedCamera.transform.forward, toCenter);
			if (currentAngle <= deadZoneAngle)
			{
				return;
			}
		}

		m_SmoothedLookAtPoint = Vector3.SmoothDamp(
			m_SmoothedLookAtPoint,
			centerPoint,
			ref m_CurrentLookAtVelocity,
			m_LookAtSmoothTime);

		ApplyLookAtRotation(m_SmoothedLookAtPoint);
	}

	/// <summary>
	/// 得点先チームに対応するゴール前カメラアンカーを取得します。
	/// </summary>
	public Transform GetGoalAnchor(ETeamType scoringTeam)
	{
		EnsureAnchors();
		Transform anchor = GetPrimaryAnchorOrFallback(scoringTeam);
		if (anchor == null)
		{
			anchor = GetAnyGoalAnchor();
		}
		return anchor;
	}

	private Transform GetPrimaryAnchorOrFallback(ETeamType scoringTeam)
	{
		Transform[] candidates = scoringTeam == ETeamType.Red ? m_RedGoalAnchorCandidates : m_BlueGoalAnchorCandidates;
		if (candidates != null)
		{
			for (int i = 0; i < candidates.Length; i++)
			{
				if (candidates[i] != null)
				{
					return candidates[i];
				}
			}
		}

		return scoringTeam == ETeamType.Red ? m_AutoRedGoalAnchor : m_AutoBlueGoalAnchor;
	}

	private Transform GetAnyGoalAnchor()
	{
		Transform red = GetPrimaryAnchorOrFallback(ETeamType.Red);
		return red != null ? red : GetPrimaryAnchorOrFallback(ETeamType.Blue);
	}

	/// <summary>
	/// 得点先チームに対応するゴールカメラ候補アンカーを重複なく収集します。
	/// </summary>
	public void CollectGoalAnchorCandidates(ETeamType scoringTeam, List<Transform> results)
	{
		if (results == null)
		{
			return;
		}

		EnsureAnchors();
		Transform[] candidates = (scoringTeam == ETeamType.Red) ? m_RedGoalAnchorCandidates : m_BlueGoalAnchorCandidates;
		bool addedFromCandidates = false;
		if (candidates != null)
		{
			for (int i = 0; i < candidates.Length; i++)
			{
				if (candidates[i] != null && !results.Contains(candidates[i]))
				{
					results.Add(candidates[i]);
					addedFromCandidates = true;
				}
			}
		}

		if (!addedFromCandidates)
		{
			Transform fallback = GetGoalAnchor(scoringTeam);
			if (fallback != null && !results.Contains(fallback))
			{
				results.Add(fallback);
			}
		}
	}

	/// <summary>
	/// リプレイ再生中のゴールカメラ上書き追従を開始・解除します。
	/// </summary>
	public void SetReplayOverride(bool active, ETeamType scoringTeam, Transform replayBallTransform, Transform anchorOverride = null)
	{
		m_IsReplayOverrideActive = active;
		m_ReplayScoringTeam = scoringTeam;
		m_ReplayBallTarget = replayBallTransform;
		m_ReplayAnchorOverride = anchorOverride;
		CancelTransitionAndGoalTimers();

		if (!active)
		{
			m_ReplayAnchorOverride = null;
			return;
		}

		Transform anchor = m_ReplayAnchorOverride != null ? m_ReplayAnchorOverride : GetGoalAnchor(scoringTeam);
		m_ActiveGoalAnchor = anchor;
		SwitchShot(ECameraShotType.GoalArea, true);
		SnapGoalCameraToAnchor(anchor, replayBallTransform);
	}

	/// <summary>
	/// リプレイ中のゴールカメラ追従回転の固定状態を切り替えます。
	/// </summary>
	public void SetReplayGoalLookLocked(bool locked)
	{
		m_IsGoalLookLocked = locked;
	}

	private void UpdateGoalShot(Transform anchor, Transform overrideBall = null)
	{
		if (m_ManagedCamera == null) return;

		if (anchor != null)
		{
			// ゴールカメラは定点アンカー位置へ補間なしで固定配置
			m_ManagedCamera.transform.position = anchor.position;
		}

		if (m_IsGoalLookLocked)
		{
			return;
		}

		Vector3 targetLookAt = overrideBall != null
			? overrideBall.position
			: (m_CachedBall != null ? m_CachedBall.transform.position : Vector3.zero);

		// ライブ観戦中のゴール演出でボールがカメラ付近・真上・背面へ抜ける際は回転を固定して酔いを防ぎます。
		if (!m_IsReplayOverrideActive &&
			MatchManager.Instance != null &&
			MatchManager.Instance.MatchState == MatchManager.EMatchState.GoalCelebration)
		{
			Vector3 toBall = targetLookAt - m_ManagedCamera.transform.position;
			float distSqr = toBall.sqrMagnitude;
			if (distSqr < 12.25f)
			{
				m_IsGoalLookLocked = true;
				return;
			}

			Vector3 dir = toBall / Mathf.Sqrt(distSqr);
			if (Mathf.Abs(dir.y) > 0.92f ||
				(m_HasInitialGoalLookDirection && Vector3.Dot(m_InitialGoalLookDirection, dir) <= 0.1f))
			{
				m_IsGoalLookLocked = true;
				return;
			}
		}

		m_SmoothedLookAtPoint = Vector3.SmoothDamp(m_SmoothedLookAtPoint, targetLookAt, ref m_CurrentLookAtVelocity, 0.15f);

		ApplyLookAtRotation(m_SmoothedLookAtPoint);
	}

	private void ApplyLookAtRotation(Vector3 lookAtPoint)
	{
		if (m_ManagedCamera == null) return;

		Vector3 lookDir = lookAtPoint - m_ManagedCamera.transform.position;
		if (lookDir.sqrMagnitude > 0.001f)
		{
			// 天地(Vector3.up)を絶対維持
			m_ManagedCamera.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
		}
	}

	private void OnDestroy()
	{
		for (int i = 0; i < m_FallbackOverviewPoints.Count; i++)
		{
			if (m_FallbackOverviewPoints[i] != null)
			{
				Destroy(m_FallbackOverviewPoints[i].gameObject);
			}
		}
		m_FallbackOverviewPoints.Clear();
	}
}
