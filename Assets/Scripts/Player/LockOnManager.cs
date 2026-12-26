using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 電撃・追尾パス中に対象を自動検索するロックオン管理クラス。
/// </summary>
[RequireComponent(typeof(PlayerBallCarrier))]
[RequireComponent(typeof(PlayerInputReceiver))]
public class LockOnManager : MonoBehaviour, ILockOnProvider
{
	[Header("カメラ")]
	[SerializeField] private Camera m_TargetCamera;

	[Header("電撃チャージ")]
	[SerializeField] private ElectricAction m_ElectricAction;

	[Header("検索設定")]
	[Tooltip("ロックオン対象を検索する最大距離")]
	[SerializeField, Min(0.1f)]
	private float m_MaxSearchDistance = 30f;

	[Header("ロックオン検索範囲UI")]
	private RectTransform m_LockOnSearchCircle;
	[Tooltip("チェックでロックオンの時のみ円を出す")]
	[SerializeField] private bool m_ShowSearchCircleOnlyWhenLockedOn = true;

	[Tooltip("レティクル周辺の検索範囲")]
	[SerializeField, Range(0.01f, 0.5f)]
	private float m_ReticleSearchRadius = 0.18f;

	[Tooltip("ボールを優先する度合い")]
	[SerializeField, Range(0f, 1f)]
	private float m_BallPriority = 0.35f;

	[Header("ゴール設定")]
	[SerializeField]
	private string m_EnemyGoalTag = "Goal";

	[Header("ロックオンマーカー")]
	private RectTransform m_LockOnTargetMarker;
	[Tooltip("マーカーが最大サイズになる距離")]
	[SerializeField] private float m_MarkerNearDistance = 5f; [Tooltip("マーカーが最小サイズになる距離")]
	[SerializeField]
	private float m_MarkerFarDistance = 30f;
	[Tooltip("対象が近いときのマーカーサイズ")]
	[SerializeField]
	private float m_MarkerMaxSize = 80f;
	[Tooltip("対象が遠いときのマーカーサイズ")]
	[SerializeField]
	private float m_MarkerMinSize = 25f;

	// GameSceneUIManagerから受け取るUI
	private GameObject m_AimRerticle;
	private GameObject m_LockOnUI;

	private PlayerBallCarrier m_BallCarrier;
	private NetworkObject m_NetworkObject;
	private PlayerNetworkProfile m_PlayerProfile;
	private PlayerAimGuide m_AimGuide;

	private ELockOnSearchMode m_CurrentSearchMode =
		ELockOnSearchMode.None;

	private ELockOnTargetType m_CurrentTargetType =
		ELockOnTargetType.None;

	[Header("デバッグログ")]
	[SerializeField]
	private bool m_EnableDebugLog = true;

	private GameObject m_PreviousTarget;
	private float m_NextDebugSearchLogTime;

	// UI・ターゲット参照キャッシュ(毎フレームのGetComponent/Canvas更新を抑制)
	private Canvas m_SearchCircleCanvas;
	private RectTransform m_SearchCircleCanvasRect;
	private int m_CachedSearchCirclePixelWidth = -1;
	private int m_CachedSearchCirclePixelHeight = -1;
	private float m_CachedReticleSearchRadius = -1.0f;
	private RenderMode m_CachedSearchCircleRenderMode;
	private GameObject m_CachedTargetComponentOwner;
	private Collider m_CachedTargetCollider;
	private Renderer m_CachedTargetRenderer;
	private Vector3 m_LastMarkerScreenPos;
	private float m_LastMarkerSize = -1.0f;

	/// <summary>
	/// ロックオンのデバッグログを出力
	/// </summary>
	private void LogDebug(string message)
	{
		if (!m_EnableDebugLog)
		{
			return;
		}

		Debug.Log(
			$"[LockOn] {message}",
			this);
	}

	/// <summary>
	/// 毎フレームの過度なログ出力を抑えつつ、定期的に詳細ログを出力可能か判定
	/// </summary>
	private bool CanLogSearchDetail()
	{
		if (!m_EnableDebugLog)
		{
			return false;
		}

		if (Time.time < m_NextDebugSearchLogTime)
		{
			return false;
		}

		m_NextDebugSearchLogTime = Time.time + 0.3f;
		return true;
	}

	// 現在ロックオンしているGameObject
	public GameObject CurrentTarget { get; private set; }

	// プロパティ
	public bool HasTarget => CurrentTarget != null;

	/// <summary>ILockOnProvider: 現在捕捉している対象の種類</summary>
	public ELockOnTargetType CurrentTargetType =>
		m_CurrentTargetType;

	/// <summary>ILockOnProvider: 現在捕捉している対象のGameObject</summary>
	public GameObject CurrentTargetObject =>
		CurrentTarget;

	/// <summary>ILockOnProvider: 有効な対象が存在するか</summary>
	public bool HasValidTarget =>
		CurrentTarget != null;

	/// <summary>ILockOnProvider: ロックオン検索範囲の正規化半径</summary>
	public float ReticleSearchRadius =>
		m_ReticleSearchRadius;

	/// <summary>
	/// ILockOnProvider: 現在捕捉しているロックオン対象のワールド座標を取得します。
	/// </summary>
	public bool TryGetCurrentTargetWorldPosition(out Vector3 worldPosition)
	{
		if (CurrentTarget == null)
		{
			worldPosition = Vector3.zero;
			return false;
		}

		worldPosition = GetTargetPosition(CurrentTarget);
		return true;
	}

#if UNITY_EDITOR
	private void OnValidate()
	{
		UpdateLockOnSearchCircleSize();
	}
#endif

	private void Awake()
	{
		m_BallCarrier = GetComponent<PlayerBallCarrier>();
		m_NetworkObject = GetComponent<NetworkObject>();
		m_PlayerProfile = GetComponent<PlayerNetworkProfile>();
		m_AimGuide = GetComponent<PlayerAimGuide>();

		EnsureTargetCamera();

		if (m_LockOnTargetMarker != null)
		{
			m_LockOnTargetMarker.gameObject.SetActive(false);
		}

		UpdateLockOnDisplayUI();
		UpdateLockOnSearchCircleSize();
	}

	/// <summary>
	/// ターゲット検索に使用するカメラを外部から設定します。
	/// </summary>
	public void SetTargetCamera(Camera camera)
	{
		m_TargetCamera = camera;
	}

	/// <summary>
	/// GameSceneUIManagerからCanvas上のUI参照を受け取ります。
	/// </summary>
	public void SetUIReferences(
		RectTransform searchCircle,
		RectTransform targetMarker,
		GameObject aimReticle,
		GameObject lockOnUI,
		Camera targetCamera)
	{
		m_LockOnSearchCircle = searchCircle;
		m_LockOnTargetMarker = targetMarker;
		m_AimRerticle = aimReticle;
		m_LockOnUI = lockOnUI;

		// カメラもGameSceneUIManagerから受け取る
		SetTargetCamera(targetCamera);

		CacheSearchCircleCanvas();
		InvalidateSearchCircleLayoutCache();
		m_LastMarkerSize = -1.0f;

		// 接続時の初期表示状態
		SetObjectActiveIfChanged(m_LockOnTargetMarker != null ? m_LockOnTargetMarker.gameObject : null, false);
		SetObjectActiveIfChanged(m_LockOnUI, false);
		SetObjectActiveIfChanged(m_LockOnSearchCircle != null ? m_LockOnSearchCircle.gameObject : null, true);

		UpdateLockOnSearchCircleSize();
	}

	/// <summary>
	/// ターゲット検索に使用するカメラを確保します。
	/// 未設定または無効な場合はCamera.mainおよび有効なカメラから自動再取得します。
	/// </summary>
	private bool EnsureTargetCamera()
	{
		if (m_TargetCamera != null &&
			m_TargetCamera.isActiveAndEnabled &&
			m_TargetCamera.targetDisplay == 0)
		{
			return true;
		}

		Camera mainCam = Camera.main;
		if (mainCam != null &&
			mainCam.isActiveAndEnabled &&
			mainCam.targetDisplay == 0)
		{
			m_TargetCamera = mainCam;
			return true;
		}

		m_TargetCamera = null;
		return false;
	}

	private void OnDisable()
	{
		SetSearchMode(ELockOnSearchMode.None);
	}

	private void Update()
	{
		if (m_NetworkObject != null &&
			m_NetworkObject.IsSpawned &&
			!m_NetworkObject.IsOwner)
		{
			return;
		}

		UpdateLockOnDisplayUI();
		if (m_LockOnSearchCircle != null && m_LockOnSearchCircle.gameObject.activeSelf)
		{
			UpdateLockOnSearchCircleSize();
		}
		UpdateLockOnMarker();
	}

	// 旧キー操作との互換用
	public void LockOn()
	{
		if (m_BallCarrier == null)
		{
			return;
		}

		SetSearchMode(
			m_BallCarrier.HasBall
			? ELockOnSearchMode.BallHolder
			: ELockOnSearchMode.NonBallHolder);

		UpdateTargetSearch();
	}

	/// <summary>
	/// ロックオン状態に応じてUIの表示を切り替える
	/// </summary>
	private void UpdateLockOnDisplayUI()
	{
		bool isLockedOn = CurrentTarget != null;

		SetObjectActiveIfChanged(m_AimRerticle, !isLockedOn);
		SetObjectActiveIfChanged(m_LockOnUI, isLockedOn);

		// ロックオン探索円の表示切り替え
		if (m_LockOnSearchCircle != null)
		{
			// 円形エネルギーゲージは常時表示
			SetObjectActiveIfChanged(m_LockOnSearchCircle.gameObject, true);
		}
	}

	private void CacheSearchCircleCanvas()
	{
		m_SearchCircleCanvas = m_LockOnSearchCircle != null
			? m_LockOnSearchCircle.GetComponentInParent<Canvas>()
			: null;
		m_SearchCircleCanvasRect = m_SearchCircleCanvas != null
			? m_SearchCircleCanvas.transform as RectTransform
			: null;
	}

	private void InvalidateSearchCircleLayoutCache()
	{
		m_CachedSearchCirclePixelWidth = -1;
		m_CachedSearchCirclePixelHeight = -1;
		m_CachedReticleSearchRadius = -1.0f;
	}

	private static void SetObjectActiveIfChanged(GameObject target, bool active)
	{
		if (target != null && target.activeSelf != active)
		{
			target.SetActive(active);
		}
	}

	/// <summary>
	/// ロックオン検索範囲UIの大きさと位置を更新
	/// </summary>
	private void UpdateLockOnSearchCircleSize()
	{
		if (m_LockOnSearchCircle == null ||
			!EnsureTargetCamera())
		{
			return;
		}

		if (m_SearchCircleCanvas == null || m_SearchCircleCanvasRect == null)
		{
			CacheSearchCircleCanvas();
		}

		if (m_SearchCircleCanvas == null || m_SearchCircleCanvasRect == null)
		{
			return;
		}

		// カメラの画面サイズ
		int pixelWidth = m_TargetCamera.pixelWidth;
		int pixelHeight = m_TargetCamera.pixelHeight;
		RenderMode renderMode = m_SearchCircleCanvas.renderMode;

		if (pixelWidth == m_CachedSearchCirclePixelWidth &&
			pixelHeight == m_CachedSearchCirclePixelHeight &&
			Mathf.Approximately(m_ReticleSearchRadius, m_CachedReticleSearchRadius) &&
			renderMode == m_CachedSearchCircleRenderMode)
		{
			return;
		}

		m_CachedSearchCirclePixelWidth = pixelWidth;
		m_CachedSearchCirclePixelHeight = pixelHeight;
		m_CachedReticleSearchRadius = m_ReticleSearchRadius;
		m_CachedSearchCircleRenderMode = renderMode;

		float shortSide =
			Mathf.Min(pixelWidth, pixelHeight);

		// 検索範囲の半径(ピクセル)
		float searchRadiusPixels =
			shortSide * m_ReticleSearchRadius;

		// カメラの画面中央
		Vector2 screenCenter =
			m_TargetCamera.pixelRect.center;

		// Canvasの座標に変換するカメラ
		Camera uiCamera =
			renderMode == RenderMode.ScreenSpaceOverlay
			? null
			: m_SearchCircleCanvas.worldCamera;

		// 画面中央をCanvas座標に変換
		if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
			m_SearchCircleCanvasRect,
			screenCenter,
			uiCamera,
			out Vector2 localCenter))
		{
			return;
		}

		// 検索範囲の右端をCanvas座標に変換
		Vector2 screenRight =
			screenCenter + new Vector2(searchRadiusPixels, 0f);

		if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
			m_SearchCircleCanvasRect,
			screenRight,
			uiCamera,
			out Vector2 localRight))
		{
			return;
		}

		// Canvas上での検索半径
		float localRadius =
			Vector2.Distance(localCenter, localRight);

		// 画像内の明るい円形ラインの半径割合
		// 現在の円形素材に合わせた補正値
		const float visibleRadiusRatio = 0.96f;

		// UIサイズを計算
		float diameter =
			(localRadius * 2f) / visibleRadiusRatio;

		// UIの位置と大きさを更新
		m_LockOnSearchCircle.anchoredPosition =
			localCenter;

		m_LockOnSearchCircle.sizeDelta =
			new Vector2(diameter, diameter);
	}

	// =========================================================================
	// ILockOnProvider インターフェース窓口
	// =========================================================================

	/// <summary>
	/// 検索モードを設定
	/// </summary>
	public void SetSearchMode(ELockOnSearchMode mode)
	{
		if (m_CurrentSearchMode == mode)
		{
			return;
		}

		m_CurrentSearchMode = mode;

		if (mode == ELockOnSearchMode.None)
		{
			LogDebug("検索終了");

			ClearTarget();
		}
		else
		{
			LogDebug($"ロックオン検索開始: Mode = {mode}");

			UpdateTargetSearch();
		}
	}

	/// <summary>
	/// 現在のモードに応じて対象を検索
	/// </summary>
	public void UpdateTargetSearch()
	{
		if (m_CurrentSearchMode == ELockOnSearchMode.None ||
			m_BallCarrier == null)
		{
			return;
		}

		if (!EnsureTargetCamera())
		{
			if (CanLogSearchDetail())
			{
				LogDebug("検索中断: 有効なカメラが取得できていません。");
			}
			return;
		}

		if (m_NetworkObject != null &&
			m_NetworkObject.IsSpawned &&
			!m_NetworkObject.IsOwner)
		{
			return;
		}

		bool hasBall = m_BallCarrier.HasBall;

		if (hasBall &&
			m_CurrentSearchMode != ELockOnSearchMode.BallHolder)
		{
			m_CurrentSearchMode = ELockOnSearchMode.BallHolder;
		}
		else if (!hasBall &&
				 m_CurrentSearchMode != ELockOnSearchMode.NonBallHolder)
		{
			m_CurrentSearchMode = ELockOnSearchMode.NonBallHolder;
		}

		GameObject bestTarget = null;
		ELockOnTargetType bestType = ELockOnTargetType.None;
		float bestScore = float.MaxValue;
		PlayerNetworkProfile[] players = FindObjectsByType<PlayerNetworkProfile>(FindObjectsSortMode.None);
		BallController activeBall = ResolveActiveBall();

		if (m_CurrentSearchMode == ELockOnSearchMode.NonBallHolder)
		{
			// ボールを検索(味方が所持中のボールは除外)
			FindBallCandidate(
				players,
				ref bestTarget,
				ref bestType,
				ref bestScore);

			// ボール所持中の敵プレイヤーのみを検索
			FindPlayerCandidates(
				false,
				players,
				activeBall,
				ref bestTarget,
				ref bestType,
				ref bestScore);
		}
		else
		{
			// ボール未所持の味方を検索
			FindPlayerCandidates(
				true,
				players,
				activeBall,
				ref bestTarget,
				ref bestType,
				ref bestScore);

			// 相手ゴールを検索
			FindEnemyGoalCandidates(
				ref bestTarget,
				ref bestType,
				ref bestScore);
		}

		// 検索結果を反映
		CurrentTarget = bestTarget;
		m_CurrentTargetType = bestType;

		// ロックオン状態をエイムガイドに通知
		m_AimGuide?.SetLockOnActive(CurrentTarget != null);

		// 対象が変更された場合のみログを出す
		if (m_PreviousTarget != CurrentTarget)
		{
			if (CurrentTarget != null)
			{
				LogDebug(
					$"ターゲット発見: {CurrentTarget.name}, " +
					$"Type = {m_CurrentTargetType}");
			}
			else if (m_PreviousTarget != null)
			{
				LogDebug("対象を見失った");
			}
			else
			{
				LogDebug("対象が見つからない");
			}

			m_PreviousTarget = CurrentTarget;
		}
	}

	/// <summary>
	/// ボールを検索(味方が所持中のボールは除外)
	/// </summary>
	private void FindBallCandidate(
		PlayerNetworkProfile[] players,
		ref GameObject bestTarget,
		ref ELockOnTargetType bestType,
		ref float bestScore)
	{
		BallController[] balls =
			FindObjectsByType<BallController>(FindObjectsSortMode.None);

		if (balls.Length == 0)
		{
			if (CanLogSearchDetail())
			{
				LogDebug("ボール候補探索: シーン上にBallControllerが見つかりません。");
			}

			return;
		}

		foreach (BallController ball in balls)
		{
			if (ball == null ||
				!ball.gameObject.activeInHierarchy ||
				(m_NetworkObject != null && !ball.CanInteractWithClient(m_NetworkObject.OwnerClientId)) ||
				IsBallHeldByAlly(ball, players))
			{
				continue;
			}

			ConsiderCandidate(
				ball.gameObject,
				ELockOnTargetType.Ball,
				ref bestTarget,
				ref bestType,
				ref bestScore);
		}
	}

	/// <summary>
	/// 味方(ボール未所持のみ)または敵プレイヤー(ボール所持中のみ)を検索
	/// </summary>
	private void FindPlayerCandidates(
		bool allies,
		PlayerNetworkProfile[] players,
		BallController activeBall,
		ref GameObject bestTarget,
		ref ELockOnTargetType bestType,
		ref float bestScore)
	{
		MatchManager match = MatchManager.Instance;
		if (players == null || players.Length == 0 ||
			(match != null && match.IsTutorialIsolationActive &&
				(m_NetworkObject == null || !match.IsTutorialFreePractice(m_NetworkObject.OwnerClientId))))
		{
			return;
		}

		ETeamType myTeam =
			m_PlayerProfile != null
			? m_PlayerProfile.Team
			: ETeamType.None;

		foreach (PlayerNetworkProfile profile in players)
		{
			if (profile == null ||
				profile.gameObject == gameObject ||
				!profile.gameObject.activeInHierarchy)
			{
				continue;
			}

			if (match != null && m_NetworkObject != null &&
				match.ShouldSeparateTutorialPlayers(m_NetworkObject.OwnerClientId, profile.OwnerClientId))
			{
				continue;
			}

			bool sameTeam =
				myTeam != ETeamType.None &&
				profile.Team == myTeam;

			if (allies != sameTeam)
			{
				continue;
			}

			if (myTeam == ETeamType.None ||
				profile.Team == ETeamType.None)
			{
				continue;
			}

			bool isHoldingBall = IsPlayerHoldingBall(profile, activeBall);

			// 味方はパス対象のため未所持のみ、敵は電撃スタン対象のためボール所持中のみ許可します。
			if (allies ? isHoldingBall : !isHoldingBall)
			{
				continue;
			}

			ConsiderCandidate(
				profile.gameObject,
				allies
					? ELockOnTargetType.AllyPlayer
					: ELockOnTargetType.EnemyPlayer,
				ref bestTarget,
				ref bestType,
				ref bestScore);
		}
	}

	private static BallController ResolveActiveBall()
	{
		if (MatchManager.Instance != null && MatchManager.Instance.MatchBall != null)
		{
			return MatchManager.Instance.MatchBall;
		}

		return FindFirstObjectByType<BallController>();
	}

	private static bool IsPlayerHoldingBall(PlayerNetworkProfile profile, BallController activeBall)
	{
		if (profile == null)
		{
			return false;
		}

		if (activeBall != null && activeBall.IsSpawned && profile.IsSpawned)
		{
			return activeBall.HasHolder && activeBall.CurrentHolderId == profile.OwnerClientId;
		}

		return profile.TryGetComponent(out PlayerBallCarrier carrier) && carrier.HasBall;
	}

	private bool IsBallHeldByAlly(BallController ball, PlayerNetworkProfile[] players)
	{
		if (ball == null)
		{
			return false;
		}

		ETeamType myTeam = m_PlayerProfile != null ? m_PlayerProfile.Team : ETeamType.None;
		if (myTeam == ETeamType.None)
		{
			return false;
		}

		if (ball.IsSpawned)
		{
			if (!ball.HasHolder)
			{
				return false;
			}

			if (ball.CurrentHolder != null &&
				ball.CurrentHolder.TryGetComponent(out PlayerNetworkProfile directHolderProfile))
			{
				return directHolderProfile.Team == myTeam;
			}

			if (players != null)
			{
				for (int i = 0; i < players.Length; i++)
				{
					PlayerNetworkProfile profile = players[i];
					if (profile != null && profile.IsSpawned && profile.OwnerClientId == ball.CurrentHolderId)
					{
						return profile.Team == myTeam;
					}
				}
			}

			return false;
		}

		PlayerNetworkProfile parentProfile = ball.GetComponentInParent<PlayerNetworkProfile>();
		return parentProfile != null && parentProfile.Team == myTeam;
	}

	/// <summary>
	/// 相手ゴールを検索
	/// </summary>
	private void FindEnemyGoalCandidates(
		ref GameObject bestTarget,
		ref ELockOnTargetType bestType,
		ref float bestScore)
	{
		if (string.IsNullOrWhiteSpace(m_EnemyGoalTag))
		{
			return;
		}

		ETeamType myTeam =
			m_PlayerProfile != null
			? m_PlayerProfile.Team
			: ETeamType.None;

		if (myTeam == ETeamType.None)
		{
			return;
		}

		GameObject[] goals;

		try
		{
			goals = GameObject.FindGameObjectsWithTag(
				m_EnemyGoalTag);
		}
		catch (UnityException)
		{
			return;
		}

		foreach (GameObject goal in goals)
		{
			if (goal == null)
			{
				continue;
			}

			// 自チームが得点できる相手側ゴールのみを対象にし、自陣ゴールを除外します。
			GoalController goalController =
				goal.GetComponentInParent<GoalController>() ??
				goal.GetComponentInChildren<GoalController>();

			if (goalController != null &&
				goalController.ScoringTeam != myTeam)
			{
				continue;
			}

			ConsiderCandidate(
				goal,
				ELockOnTargetType.EnemyGoal,
				ref bestTarget,
				ref bestType,
				ref bestScore);
		}
	}

	/// <summary>
	/// 検索対象が条件を満たすか判定
	/// </summary>
	private void ConsiderCandidate(
		GameObject candidate,
		ELockOnTargetType type,
		ref GameObject bestTarget,
		ref ELockOnTargetType bestType,
		ref float bestScore)
	{
		if (candidate == null ||
			candidate == gameObject)
		{
			return;
		}

		Vector3 worldPosition =
			GetTargetPosition(candidate);

		float worldDistance =
			Vector3.Distance(
				transform.position,
				worldPosition);

		bool canLog = CanLogSearchDetail();

		if (worldDistance > m_MaxSearchDistance)
		{
			if (canLog && type == ELockOnTargetType.Ball)
			{
				LogDebug(
					$"ボール除外: 距離超過 (現在={worldDistance:F1}m > 最大={m_MaxSearchDistance:F1}m)");
			}

			return;
		}

		Vector3 viewport =
			m_TargetCamera.WorldToViewportPoint(
				worldPosition);

		if (viewport.z <= 0f)
		{
			if (canLog && type == ELockOnTargetType.Ball)
			{
				LogDebug(
					$"ボール除外: カメラ背面 (Viewport.z={viewport.z:F2})");
			}

			return;
		}

		// カメラ画面上の中央から対象までの距離を計算
		float pixelWidth = m_TargetCamera.pixelWidth;
		float pixelHeight = m_TargetCamera.pixelHeight;

		Vector2 screenOffset = new Vector2(
			(viewport.x - 0.5f) * pixelWidth,
			(viewport.y - 0.5f) * pixelHeight
		);

		// 画面の短辺を基準に正規化
		float shortSide = Mathf.Min(pixelWidth, pixelHeight);

		float screenDistance =
			screenOffset.magnitude / shortSide;

		// 検索範囲外なら除外
		if (screenDistance > m_ReticleSearchRadius)
		{
			if (canLog && type == ELockOnTargetType.Ball)
			{
				LogDebug(
					$"ボール除外: レティクル外 " +
					$"(距離={screenDistance:F3} > 半径={m_ReticleSearchRadius:F3})");
			}

			return;
		}

		float score =
			screenDistance +
			(worldDistance /
			Mathf.Max(0.1f, m_MaxSearchDistance)) * 0.05f;

		// ボールを優先
		if (type == ELockOnTargetType.Ball)
		{
			score -= m_BallPriority;

			if (canLog)
			{
				LogDebug(
					$"ボール適合: 画面距離={screenDistance:F3}, ワールド距離={worldDistance:F1}m, Score={score:F3}");
			}
		}

		if (score < bestScore)
		{
			bestScore = score;
			bestTarget = candidate;
			bestType = type;
		}
	}

	/// <summary>
	/// 対象の中心座標を取得
	/// </summary>
	private Vector3 GetTargetPosition(GameObject target)
	{
		if (m_CachedTargetComponentOwner != target)
		{
			m_CachedTargetComponentOwner = target;
			m_CachedTargetCollider = target.GetComponentInChildren<Collider>();
			m_CachedTargetRenderer = m_CachedTargetCollider == null
				? target.GetComponentInChildren<Renderer>()
				: null;
		}

		if (m_CachedTargetCollider != null)
		{
			return m_CachedTargetCollider.bounds.center;
		}

		if (m_CachedTargetRenderer != null)
		{
			return m_CachedTargetRenderer.bounds.center;
		}

		return target.transform.position;
	}

	/// <summary>
	/// ロックオン解除
	/// </summary>
	public void ReleaseTarget()
	{
		CurrentTarget = null;
		m_CurrentTargetType = ELockOnTargetType.None;
		SetObjectActiveIfChanged(m_LockOnTargetMarker != null ? m_LockOnTargetMarker.gameObject : null, false);

		m_AimGuide?.SetLockOnActive(false);
	}

	public void ClearTarget()
	{
		if (CurrentTarget != null)
		{
			LogDebug(
				$"ターゲット解放: {CurrentTarget.name}");
		}

		CurrentTarget = null;
		m_CurrentTargetType = ELockOnTargetType.None;
		m_PreviousTarget = null;
		SetObjectActiveIfChanged(m_LockOnTargetMarker != null ? m_LockOnTargetMarker.gameObject : null, false);

		m_AimGuide?.SetLockOnActive(false);

		UpdateLockOnDisplayUI();
	}

	/// <summary>
	/// 最優先ターゲットの位置にロックオンマーカーを表示
	/// </summary>
	private void UpdateLockOnMarker()
	{
		if (m_LockOnTargetMarker == null ||
			!EnsureTargetCamera())
		{
			return;
		}

		// ターゲットが存在しない場合は非表示
		if (CurrentTarget == null)
		{
			SetObjectActiveIfChanged(m_LockOnTargetMarker.gameObject, false);
			return;
		}

		// 対象の中心座標を取得
		Vector3 worldPosition =
			GetTargetPosition(CurrentTarget);

		// カメラから対象までの距離
		float distance =
			Vector3.Distance(
				m_TargetCamera.transform.position,
				worldPosition);

		// 距離を0～1に変換
		float distanceRatio = Mathf.InverseLerp(
			m_MarkerNearDistance,
			m_MarkerFarDistance,
			distance);

		// 近いほど大きく、遠いほど小さくする
		float markerSize = Mathf.Lerp(
			m_MarkerMaxSize,
			m_MarkerMinSize,
			distanceRatio);

		// ワールド座標をスクリーン座標に変換
		Vector3 screenPosition =
			m_TargetCamera.WorldToScreenPoint(worldPosition);

		// カメラの背面にいる場合は非表示
		if (screenPosition.z <= 0f)
		{
			SetObjectActiveIfChanged(m_LockOnTargetMarker.gameObject, false);
			return;
		}

		// カメラの表示範囲外なら非表示
		Rect cameraRect = m_TargetCamera.pixelRect;

		if (!cameraRect.Contains(
			new Vector2(screenPosition.x, screenPosition.y)))
		{
			SetObjectActiveIfChanged(m_LockOnTargetMarker.gameObject, false);
			return;
		}

		// マーカーを対象の画面位置に配置(値変化時のみ更新してCanvas再構築を抑制)
		SetObjectActiveIfChanged(m_LockOnTargetMarker.gameObject, true);
		if (Mathf.Abs(markerSize - m_LastMarkerSize) > 0.01f)
		{
			m_LastMarkerSize = markerSize;
			m_LockOnTargetMarker.sizeDelta = new Vector2(markerSize, markerSize);
		}

		if ((screenPosition - m_LastMarkerScreenPos).sqrMagnitude > 0.001f)
		{
			m_LastMarkerScreenPos = screenPosition;
			m_LockOnTargetMarker.position = screenPosition;
		}
	}
}
