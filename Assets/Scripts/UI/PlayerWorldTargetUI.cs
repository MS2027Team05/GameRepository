using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ボール・ゴール・プレイヤーの位置を画面上に表示するUIを管理します。
/// </summary>
[DefaultExecutionOrder(1000)]
public class PlayerWorldTargetUI : MonoBehaviour
{
	[Header("ボールUI")]
	[SerializeField] private GameObject m_BallRoot;
	[SerializeField] private GameObject m_BallBlue;
	[SerializeField] private GameObject m_BallRed;
	[SerializeField] private GameObject m_BallNormal;

	[Tooltip("ONの場合、相手がボールを持っていても常に緑色で表示します。")]
	[SerializeField] private bool m_BallAlwaysGreen = false;

	[Header("ゴールUIテンプレート")]
	[Tooltip("Goal以下のUIをテンプレートとして使用します。")]
	[SerializeField] private GameObject m_GoalTemplate;
	[SerializeField] private GameObject m_GoalBlue;
	[SerializeField] private GameObject m_GoalRed;

	[Header("プレイヤーUIテンプレート")]
	[Tooltip("Player以下のUIをテンプレートとして使用します。")]
	[SerializeField] private GameObject m_PlayerTemplate;
	[SerializeField] private GameObject m_PlayerBlue;
	[SerializeField] private GameObject m_PlayerRed;

	[Header("自分が投げた後のボールUI表示遅延")]
	[Tooltip("自分がボールを投げてから、ボールUIを再表示するまでの時間です。")]
	[SerializeField, Min(0f)]
	private float m_BallMarkerDelayAfterThrow = 2f;

	[Header("対象位置の調整")]
	[Tooltip("ボールUIの表示位置を上方向へずらす量です。")]
	[SerializeField] private float m_BallHeightOffset = 0.5f;

	[Tooltip("ゴールUIの表示位置を上方向へずらす量です。")]
	[SerializeField] private float m_GoalHeightOffset = 3.0f;

	[Tooltip("プレイヤーUIの表示位置を上方向へずらす量です。")]
	[SerializeField] private float m_PlayerHeightOffset = 2.0f;

	[Header("UIサイズ設定")]
	[Tooltip("ボールUIの基本サイズ倍率です。")]
	[SerializeField, Range(0.01f, 1f)]
	private float m_BallMarkerScale = 0.1f;

	[Tooltip("ゴールUIの基本サイズ倍率です。")]
	[SerializeField, Range(0.01f, 1f)]
	private float m_GoalMarkerScale = 0.1f;

	[Tooltip("プレイヤーUIの基本サイズ倍率です。")]
	[SerializeField, Range(0.01f, 1f)]
	private float m_PlayerMarkerScale = 0.1f;

	[Header("画面外のUI表示設定")]
	[Tooltip("ONの場合、画面外の対象UIを非表示にします。OFFの場合は画面端に表示します。")]
	[SerializeField] private bool m_HideWhenOffScreen = true;

	[Tooltip("画面端に表示するときの余白です（ピクセル）。")]
	[SerializeField] private float m_EdgeMargin = 40f;

	[Tooltip("画面端に表示するときのUIの縮小率です。")]
	[SerializeField, Range(0.1f, 1f)]
	private float m_EdgeMarkerScale = 0.65f;

	[System.Serializable]
	private class ArrowOffsetSettings
	{
		[Header("方向別の位置調整")]
		public Vector2 m_Up = new Vector2(0f, 75f);
		public Vector2 m_Down = new Vector2(0f, -75f);
		public Vector2 m_Left = new Vector2(-75f, 0f);
		public Vector2 m_Right = new Vector2(75f, 0f);
	}

	[Header("ボール矢印の位置調整")]
	[SerializeField]
	private ArrowOffsetSettings m_BallArrowOffsets = new ArrowOffsetSettings();

	[Header("ゴール矢印の位置調整")]
	[SerializeField]
	private ArrowOffsetSettings m_GoalArrowOffsets = new ArrowOffsetSettings();

	[Header("プレイヤー矢印の位置調整")]
	[SerializeField]
	private ArrowOffsetSettings m_PlayerArrowOffsets = new ArrowOffsetSettings();

	[Header("距離・遮蔽による透明度設定")]
	[Tooltip("この距離以内に入ると味方プレイヤーUIを半透明にします。")]
	[SerializeField, Min(0f)]
	private float m_PlayerNearDistance = 45f;

	[Header("ボールの透明度")]
	[Tooltip("ボールUIの最低透明度です(0で完全透明)。")]
	[SerializeField, Range(0f, 1f)]
	private float m_BallMinAlpha;

	[Tooltip("ボールUIが最低透明度に達するカメラからの距離です。")]
	[SerializeField, Min(0f)]
	private float m_BallMinAlphaDistance;

	[Tooltip("ボールUIが透明になり始めるカメラからの距離です。")]
	[SerializeField, Min(0f)]
	private float m_BallFadeStartDistance;

	[Header("ゴールの透明度")]
	[Tooltip("ゴールUIの最低透明度です(0で完全透明)。")]
	[SerializeField, Range(0f, 1f)]
	private float m_GoalMinAlpha;

	[Tooltip("ゴールUIが最低透明度になる画面中央からの半径(画面短辺に対する割合)です。")]
	[SerializeField, Range(0f, 1f)]
	private float m_GoalMinAlphaRadiusRatio;

	[Tooltip("ゴールUIがAlpha=1.0になる画面中央からの半径(画面短辺に対する割合)です。")]
	[SerializeField, Range(0f, 1f)]
	private float m_GoalFullAlphaRadiusRatio;

	[Header("プレイヤーの透明度")]
	[Tooltip("味方プレイヤーが近距離にいる場合の透明度")]
	[SerializeField, Range(0.01f, 1f)]
	private float m_PlayerNearAlpha = 0.66f;

	[Header("味方プレイヤーUIの表示設定")]
	[Tooltip("ONの場合、ボールを持っている味方本人のUIを非表示にします。")]
	[SerializeField]
	private bool m_HidePlayerMarkerWhenHoldingBall = true;

	[Header("更新設定")]
	[Tooltip("対象の検索を行う間隔です（秒）。")]
	[SerializeField] private float m_RefreshInterval = 0.5f;
	[Tooltip("マーカー位置の平滑化追従速度です(0以下で補間なし、大きいほど即応)。")]
	[SerializeField, Min(0f)]
	private float m_PositionSmoothSpeed = 45f;

	// GameSceneUIManagerから受け取るカメラ
	private Camera m_TargetCamera;

	private RectTransform m_RootRect;
	private NetworkObject m_LocalNetworkObject;
	private PlayerNetworkProfile m_LocalProfile;

	// GameSceneUIManagerからの初期化が完了しているか
	private bool m_IsInitialized;

	private BallController m_BallController;
	private GoalController[] m_CachedGoals;
	private ulong m_CachedBallHolderClientId = ulong.MaxValue;
	private PlayerNetworkProfile m_CachedBallHolderProfile;

	private float m_NextRefreshTime;

	private Vector3 m_BallOriginalScale;

	private readonly Dictionary<int, GoalMarker> m_GoalMarkers =
		new Dictionary<int, GoalMarker>();

	private readonly Dictionary<ulong, PlayerMarker> m_PlayerMarkers =
		new Dictionary<ulong, PlayerMarker>();

	private readonly HashSet<int> m_FoundGoalIds = new HashSet<int>();
	private readonly List<int> m_RemovedGoalIds = new List<int>();
	private readonly HashSet<ulong> m_FoundPlayerIds = new HashSet<ulong>();
	private readonly List<ulong> m_RemovedPlayerIds = new List<ulong>();

	private CanvasGroup m_BallCanvasGroup;

	// ボールの種類別方向矢印
	private RectTransform m_BallBlueArrow;
	private RectTransform m_BallRedArrow;
	private RectTransform m_BallNormalArrow;

	// 矢印の初期位置を保存
	private readonly Dictionary<RectTransform, Vector2>
		m_ArrowOriginalPositions =
			new Dictionary<RectTransform, Vector2>();

	private struct MarkerSmoothState
	{
		public bool m_HasPosition;
		public bool m_WasOffScreen;
		public Vector2 m_CurrentPosition;
	}

	private readonly Dictionary<int, MarkerSmoothState> m_MarkerSmoothStates =
		new Dictionary<int, MarkerSmoothState>();

	// 前フレームで自分がボールを所持していたか
	private bool m_WasLocalPlayerHoldingBall;

	// 自分が投げたボールが飛行状態だったか
	private bool m_WasLocalThrowInFlight;

	// ボールUIの表示を再開する時刻
	private float m_BallMarkerShowTime;

	/// <summary>
	/// ゴールUIと対象ゴールの組み合わせです。
	/// </summary>
	private class GoalMarker
	{
		public GoalController m_Target;
		public MarkerView m_View;
	}

	/// <summary>
	/// プレイヤーUIと対象プレイヤーの組み合わせです。
	/// </summary>
	private class PlayerMarker
	{
		public PlayerNetworkProfile m_Target;
		public MarkerView m_View;

		// 対象プレイヤーのClientId
		public ulong m_OwnerClientId;
	}
	/// <summary>
	/// 赤・青のUIをまとめて管理します。
	/// </summary>
	private class MarkerView
	{
		public GameObject m_Root;
		public GameObject m_Blue;
		public GameObject m_Red;
		public Vector3 m_OriginalScale;

		// UI全体の透明度を制御
		public CanvasGroup m_CanvasGroup;

		// 色別の方向矢印
		public RectTransform m_BlueArrow;
		public RectTransform m_RedArrow;
	}

	private void Awake()
	{
		if (m_BallRoot != null)
		{
			m_BallOriginalScale =
				m_BallRoot.transform.localScale;

			// ボールUI全体の透明度を制御
			m_BallCanvasGroup =
				m_BallRoot.GetComponent<CanvasGroup>();

			if (m_BallCanvasGroup == null)
			{
				m_BallCanvasGroup =
					m_BallRoot.AddComponent<CanvasGroup>();
			}

			// ボールの種類別方向矢印を取得
			m_BallBlueArrow = FindArrow(m_BallBlue, "Arrow_Blue");
			m_BallRedArrow = FindArrow(m_BallRed, "Arrow_Red");
			m_BallNormalArrow = FindArrow(m_BallNormal, "Arrow_Normal");

			m_BallRoot.SetActive(false);
		}

		// ゴールとプレイヤーのUIはテンプレートとして保持します。
		if (m_GoalTemplate != null)
		{
			m_GoalTemplate.SetActive(false);
		}

		if (m_PlayerTemplate != null)
		{
			m_PlayerTemplate.SetActive(false);
		}
	}

	/// <summary>
	/// 指定したUIの子から方向矢印を取得します。
	/// </summary>
	private RectTransform FindArrow(GameObject parent, string arrowName)
	{
		if (parent == null)
		{
			return null;
		}

		Transform arrowTransform = parent.transform.Find(arrowName);

		if (arrowTransform == null)
		{
			Debug.LogWarning(
				$"[PlayerWorldTargetUI] {parent.name} に {arrowName} が見つかりません。",
				parent);
			return null;
		}

		RectTransform arrow = arrowTransform.GetComponent<RectTransform>();

		if (arrow != null)
		{
			// 矢印の初期位置を保存
			m_ArrowOriginalPositions[arrow] =
				arrow.anchoredPosition;

			arrow.gameObject.SetActive(false);
		}
		else
		{
			Debug.LogWarning(
				$"[PlayerWorldTargetUI] {arrowName} にRectTransformがありません。",
				arrowTransform);
		}

		return arrow;
	}

	/// <summary>
	/// GameSceneUIManagerから必要な参照を受け取ります。
	/// </summary>
	public void Initialize(
		RectTransform rootRect,
		NetworkObject localNetworkObject,
		PlayerNetworkProfile localProfile,
		Camera targetCamera)
	{
		m_RootRect = rootRect;
		m_LocalNetworkObject = localNetworkObject;
		m_LocalProfile = localProfile;
		m_TargetCamera = targetCamera;

		// 古いプレイヤーのUIが残っている場合は削除
		ClearGeneratedMarkers();

		m_BallController = null;
		m_CachedGoals = null;
		m_CachedBallHolderClientId = ulong.MaxValue;
		m_CachedBallHolderProfile = null;
		m_NextRefreshTime = 0f;
		m_WasLocalPlayerHoldingBall = false;
		m_WasLocalThrowInFlight = false;
		m_BallMarkerShowTime = 0f;

		if (m_RootRect == null ||
			m_LocalNetworkObject == null ||
			m_LocalProfile == null ||
			m_TargetCamera == null)
		{
			m_IsInitialized = false;

			Debug.LogError(
				"[PlayerWorldTargetUI] 初期化に必要な参照が不足しています。",
				this);

			HideAllMarkers();
			return;
		}

		m_IsInitialized = true;

		HideAllMarkers();

		Debug.Log(
			"[PlayerWorldTargetUI] 初期化が完了しました。",
			this);
	}

	/// <summary>
	/// 生成済みのゴール・プレイヤーUIを削除します。
	/// </summary>
	private void ClearGeneratedMarkers()
	{
		foreach (var pair in m_GoalMarkers)
		{
			if (pair.Value.m_View != null &&
				pair.Value.m_View.m_Root != null)
			{
				Destroy(pair.Value.m_View.m_Root);
			}
		}

		m_GoalMarkers.Clear();

		foreach (var pair in m_PlayerMarkers)
		{
			if (pair.Value.m_View != null &&
				pair.Value.m_View.m_Root != null)
			{
				Destroy(pair.Value.m_View.m_Root);
			}
		}

		m_PlayerMarkers.Clear();
		m_MarkerSmoothStates.Clear();
	}

	private void LateUpdate()
	{
		// GameSceneUIManagerから初期化されるまで待機
		if (!m_IsInitialized)
		{
			return;
		}

		// ローカルプレイヤー以外のUIは表示しません。
		if (m_LocalNetworkObject == null ||
			!m_LocalNetworkObject.IsOwner)
		{
			HideAllMarkers();
			return;
		}

		if (m_TargetCamera == null ||
			m_RootRect == null ||
			m_LocalProfile == null)
		{
			HideAllMarkers();
			return;
		}

		// 個別課題中はこのクラスが担当する3種類のマーカーだけを隠します。
		MatchManager match = MatchManager.Instance;
		if (match != null && match.ShouldHideTutorialMarkers(m_LocalNetworkObject.OwnerClientId))
		{
			HideAllMarkers();
			return;
		}

		// 一定間隔で対象を検索します。
		if (Time.time >= m_NextRefreshTime)
		{
			RefreshTargets();

			m_NextRefreshTime =
				Time.time + Mathf.Max(0.1f, m_RefreshInterval);
		}

		UpdateBallMarker();
		UpdateGoalMarkers();
		UpdatePlayerMarkers();
	}

	/// <summary>
	/// ボール・ゴール・プレイヤーの対象を検索します。
	/// </summary>
	private void RefreshTargets()
	{
		// 自由練習および本番のマーカーは個人用ではなく試合用ボールを参照します。
		MatchManager match = MatchManager.Instance;
		if (match != null && match.MatchBall != null)
		{
			m_BallController = match.MatchBall;
		}
		else if (m_BallController == null || m_BallController.IsTutorialBall)
		{
			m_BallController = null;
			// 管理対象の試合用ボールがないシーンでも個人用ボールは表示しません。
			foreach (BallController ball in FindObjectsByType<BallController>(FindObjectsSortMode.None))
			{
				if (!ball.IsTutorialBall)
				{
					m_BallController = ball;
					break;
				}
			}
		}

		// ゴールを検索(初回のみシーンから取得して再利用)
		if (m_CachedGoals == null || m_CachedGoals.Length == 0)
		{
			m_CachedGoals = FindObjectsByType<GoalController>(FindObjectsSortMode.None);
		}

		m_FoundGoalIds.Clear();

		foreach (GoalController goal in m_CachedGoals)
		{
			if (goal == null)
			{
				continue;
			}

			int instanceId = goal.GetInstanceID();
			m_FoundGoalIds.Add(instanceId);

			if (!m_GoalMarkers.ContainsKey(instanceId))
			{
				MarkerView view = CreateMarkerView(
					m_GoalTemplate,
					m_GoalBlue,
					m_GoalRed);

				if (view != null)
				{
					m_GoalMarkers.Add(
						instanceId,
						new GoalMarker
						{
							m_Target = goal,
							m_View = view
						});
				}
			}
		}

		// 既に消滅したゴールのUIを削除
		m_RemovedGoalIds.Clear();

		foreach (var pair in m_GoalMarkers)
		{
			if (!m_FoundGoalIds.Contains(pair.Key))
			{
				if (pair.Value.m_View != null && pair.Value.m_View.m_Root != null)
				{
					Destroy(pair.Value.m_View.m_Root);
				}
				m_RemovedGoalIds.Add(pair.Key);
			}
		}

		for (int i = 0; i < m_RemovedGoalIds.Count; i++)
		{
			m_GoalMarkers.Remove(m_RemovedGoalIds[i]);
		}

		// NetworkObjectからプレイヤーを検索
		if (NetworkManager.Singleton == null ||
			NetworkManager.Singleton.SpawnManager == null)
		{
			return;
		}

		m_FoundPlayerIds.Clear();

		foreach (NetworkObject networkObject in
			NetworkManager.Singleton.SpawnManager.SpawnedObjectsList)
		{
			if (networkObject == null)
			{
				continue;
			}

			if (!networkObject.TryGetComponent(out PlayerNetworkProfile profile) || profile == m_LocalProfile)
			{
				continue;
			}

			ulong networkObjectId =
				networkObject.NetworkObjectId;

			m_FoundPlayerIds.Add(networkObjectId);

			if (!m_PlayerMarkers.ContainsKey(networkObjectId))
			{
				MarkerView view = CreateMarkerView(
					m_PlayerTemplate,
					m_PlayerBlue,
					m_PlayerRed);

				if (view != null)
				{
					m_PlayerMarkers.Add(
						networkObjectId,
						new PlayerMarker
						{
							m_Target = profile,
							m_View = view,
							m_OwnerClientId = networkObject.OwnerClientId
						});
				}
			}
		}

		// DespawnされたプレイヤーのUIを削除
		m_RemovedPlayerIds.Clear();

		foreach (var pair in m_PlayerMarkers)
		{
			if (!m_FoundPlayerIds.Contains(pair.Key))
			{
				if (pair.Value.m_View != null && pair.Value.m_View.m_Root != null)
				{
					Destroy(pair.Value.m_View.m_Root);
				}
				m_RemovedPlayerIds.Add(pair.Key);
			}
		}

		for (int i = 0; i < m_RemovedPlayerIds.Count; i++)
		{
			m_PlayerMarkers.Remove(m_RemovedPlayerIds[i]);
		}
	}

	/// <summary>
	/// テンプレートを複製してUIを作成します。
	/// </summary>
	private MarkerView CreateMarkerView(
		GameObject template,
		GameObject blue,
		GameObject red)
	{
		if (template == null ||
			blue == null ||
			red == null)
		{
			Debug.LogError(
				"[PlayerWorldTargetUI] UIテンプレートまたは色別UIが設定されていません。",
				this);

			return null;
		}

		GameObject instance =
			Instantiate(template, transform);

		instance.name = template.name + "_Instance";
		instance.SetActive(true);

		// テンプレートと同じ名前の子オブジェクトを取得します。
		Transform blueTransform =
			instance.transform.Find(blue.name);

		Transform redTransform =
			instance.transform.Find(red.name);

		if (blueTransform == null || redTransform == null)
		{
			Debug.LogError(
				"[PlayerWorldTargetUI] テンプレート内に色別UIが見つかりません。",
				instance);

			Destroy(instance);
			return null;
		}

		// UI全体の透明度を制御するCanvasGroup
		CanvasGroup canvasGroup =
			instance.GetComponent<CanvasGroup>();

		if (canvasGroup == null)
		{
			canvasGroup = instance.AddComponent<CanvasGroup>();
		}

		// 色別UIの子にある方向矢印を取得
		RectTransform blueArrow =
			FindArrow(blueTransform.gameObject, "Arrow_Blue");

		RectTransform redArrow =
			FindArrow(redTransform.gameObject, "Arrow_Red");

		MarkerView view = new MarkerView
		{
			m_Root = instance,
			m_Blue = blueTransform.gameObject,
			m_Red = redTransform.gameObject,
			m_OriginalScale = instance.transform.localScale,
			m_CanvasGroup = canvasGroup,
			m_BlueArrow = blueArrow,
			m_RedArrow = redArrow
		};

		view.m_Blue.SetActive(false);
		view.m_Red.SetActive(false);

		return view;
	}


	/// <summary>
	/// ボールUIを更新します。
	/// </summary>
	private void UpdateBallMarker()
	{
		if (m_BallRoot == null)
		{
			return;
		}

		if (m_BallController == null ||
			!m_BallController.IsSpawned)
		{
			SetObjectActiveIfChanged(m_BallRoot, false);
			m_WasLocalPlayerHoldingBall = false;
			m_BallMarkerShowTime = 0f;
			return;
		}

		ulong localClientId =
			m_LocalNetworkObject.OwnerClientId;

		bool hasHolder =
			m_BallController.HasHolder;

		bool isLocalHolding =
			hasHolder &&
			m_BallController.CurrentHolderId == localClientId;

		// 自分が投げたボールが飛行中か判定
		bool isLocalThrowInFlight =
			!hasHolder &&
			m_BallController.IsShotInFlight &&
			m_BallController.LastThrowerClientId == localClientId;

		// 自分の投球が始まった瞬間だけタイマーを開始
		if (isLocalThrowInFlight && !m_WasLocalThrowInFlight)
		{
			m_BallMarkerShowTime =
				Time.time + m_BallMarkerDelayAfterThrow;

			Debug.Log("[PlayerWorldTargetUI] 自分の投球を検出。ボールUIを2秒間非表示にします。");
		}

		// 飛行状態を保存
		m_WasLocalThrowInFlight = isLocalThrowInFlight;

		// 所持状態を保存
		m_WasLocalPlayerHoldingBall = isLocalHolding;

		// 自分がボールを所持している場合は非表示
		if (isLocalHolding)
		{
			SetObjectActiveIfChanged(m_BallRoot, false);
			m_BallMarkerShowTime = 0f;
			return;
		}

		// 投球後、誰かがキャッチしたら待機を即解除
		if (m_BallMarkerShowTime > 0f && hasHolder)
		{
			m_BallMarkerShowTime = 0f;
		}

		// 投球後の待機時間中は非表示
		if (m_BallMarkerShowTime > 0f &&
			Time.time < m_BallMarkerShowTime)
		{
			SetObjectActiveIfChanged(m_BallRoot, false);
			return;
		}

		// 待機終了
		m_BallMarkerShowTime = 0f;

		GameObject selectedImage = m_BallNormal;

		if (hasHolder)
		{
			PlayerNetworkProfile holderProfile =
				FindHolderProfile(m_BallController.CurrentHolderId);

			if (holderProfile != null)
			{
				if (holderProfile.Team == ETeamType.Red)
				{
					selectedImage = m_BallRed;
				}
				else if (holderProfile.Team == ETeamType.Blue)
				{
					selectedImage = m_BallBlue;
				}
			}
		}

		SetBallImage(selectedImage);

		Vector3 position =
			m_BallController.VisualTransform.position +
			Vector3.up * m_BallHeightOffset;

		TargetMarkerScreenProjection projection =
			TargetMarkerAlphaCalculator.ProjectToScreen(
				m_TargetCamera,
				position);

		// 画面内のみ距離に応じて滑らかに透明度を変更する(画面外は1.0)
		float alpha = TargetMarkerAlphaCalculator.CalculateBallAlpha(
			projection,
			m_TargetCamera.transform.position,
			position,
			m_BallMinAlphaDistance,
			m_BallFadeStartDistance,
			m_BallMinAlpha);

		// 現在表示しているボール画像に対応する矢印を選択
		RectTransform selectedArrow = null;

		if (selectedImage == m_BallBlue)
		{
			selectedArrow = m_BallBlueArrow;
		}
		else if (selectedImage == m_BallRed)
		{
			selectedArrow = m_BallRedArrow;
		}
		else if (selectedImage == m_BallNormal)
		{
			selectedArrow = m_BallNormalArrow;
		}

		UpdateMarkerPosition(
			m_BallRoot.transform,
			projection,
			m_BallOriginalScale * m_BallMarkerScale,
			m_BallCanvasGroup,
			alpha,
			selectedArrow,
			m_BallArrowOffsets);
	}

	/// <summary>
	/// ClientIdからボールの所持者を検索します。
	/// </summary>
	private PlayerNetworkProfile FindHolderProfile(
		ulong holderClientId)
	{
		if (m_CachedBallHolderClientId == holderClientId && m_CachedBallHolderProfile != null)
		{
			return m_CachedBallHolderProfile;
		}

		m_CachedBallHolderClientId = holderClientId;
		m_CachedBallHolderProfile = null;

		if (NetworkManager.Singleton == null)
		{
			return null;
		}

		if (NetworkManager.Singleton.ConnectedClients.TryGetValue(holderClientId, out NetworkClient client) &&
			client.PlayerObject != null &&
			client.PlayerObject.TryGetComponent(out PlayerNetworkProfile connectedProfile))
		{
			m_CachedBallHolderProfile = connectedProfile;
			return m_CachedBallHolderProfile;
		}

		if (NetworkManager.Singleton.SpawnManager == null)
		{
			return null;
		}

		foreach (NetworkObject networkObject in
			NetworkManager.Singleton.SpawnManager.SpawnedObjectsList)
		{
			if (networkObject == null ||
				networkObject.OwnerClientId != holderClientId)
			{
				continue;
			}

			if (networkObject.TryGetComponent(out PlayerNetworkProfile profile))
			{
				m_CachedBallHolderProfile = profile;
				return profile;
			}
		}

		return null;
	}

	/// <summary>
	/// ボールの色別画像を切り替えます。
	/// </summary>
	private void SetBallImage(GameObject selectedImage)
	{
		SetObjectActiveIfChanged(m_BallBlue, selectedImage == m_BallBlue);
		SetObjectActiveIfChanged(m_BallRed, selectedImage == m_BallRed);
		SetObjectActiveIfChanged(m_BallNormal, selectedImage == m_BallNormal);
	}

	/// <summary>
	/// 対象までの距離から透明度を計算します。
	/// </summary>
	private float CalculateNearAlpha(
		Vector3 targetPosition,
		float nearDistance,
		float nearAlpha)
	{
		float distance = Vector3.Distance(
			m_TargetCamera.transform.position,
			targetPosition);

		if (distance <= nearDistance)
		{
			return Mathf.Clamp(nearAlpha, 0.01f, 1f);
		}

		return 1f;
	}

	/// <summary>
	/// カメラと対象の間に障害物があるか調べます。
	/// </summary>
	private bool IsTargetOccluded(
		Vector3 targetPosition,
		Transform targetTransform)
	{
		Vector3 origin = m_TargetCamera.transform.position;
		Vector3 direction = targetPosition - origin;

		float distance = direction.magnitude;

		if (distance <= 0.01f)
		{
			return false;
		}

		RaycastHit[] hits = Physics.RaycastAll(
			origin,
			direction.normalized,
			distance,
			Physics.DefaultRaycastLayers,
			QueryTriggerInteraction.Ignore);

		foreach (RaycastHit hit in hits)
		{
			Transform hitTransform = hit.collider.transform;

			// 自分のプレイヤーのColliderは無視
			if (m_LocalNetworkObject != null &&
				(hitTransform == m_LocalNetworkObject.transform ||
				 hitTransform.IsChildOf(m_LocalNetworkObject.transform)))
			{
				continue;
			}

			// 対象自身と、その子のColliderは無視
			if (targetTransform != null &&
				(hitTransform == targetTransform ||
				 hitTransform.IsChildOf(targetTransform)))
			{
				continue;
			}

			// その他のColliderが間にあれば遮蔽されている
			return true;
		}

		return false;
	}

	/// <summary>
	/// ゴールUIを更新します。
	/// ボール所持チームに応じて、攻撃対象となるゴールだけを表示します。
	/// 誰もボールを持っていない場合は自チームの攻撃対象を表示します。
	/// </summary>
	private void UpdateGoalMarkers()
	{
		// ボールが存在しない場合はすべて非表示
		if (m_BallController == null ||
			!m_BallController.IsSpawned)
		{
			foreach (var pair in m_GoalMarkers)
			{
				if (pair.Value.m_View != null)
				{
					pair.Value.m_View.m_Root.SetActive(false);
				}
			}

			return;
		}

		// 誰もボールを持っていない場合は自分のチームを基準にする
		ETeamType holderTeam = m_LocalProfile.Team;

		// ボールを持っている場合は所持者のチームを取得
		if (m_BallController.HasHolder)
		{
			PlayerNetworkProfile holderProfile =
				FindHolderProfile(m_BallController.CurrentHolderId);

			if (holderProfile == null)
			{
				foreach (var pair in m_GoalMarkers)
				{
					if (pair.Value.m_View != null)
					{
						pair.Value.m_View.m_Root.SetActive(false);
					}
				}

				return;
			}

			holderTeam = holderProfile.Team;
		}

		foreach (var pair in m_GoalMarkers)
		{
			GoalMarker marker = pair.Value;

			if (marker.m_Target == null ||
				marker.m_View == null)
			{
				continue;
			}

			// このゴールで得点できるチーム
			ETeamType scoringTeam = marker.m_Target.ScoringTeam;

			// 攻撃対象ではないゴールは非表示
			if (scoringTeam != holderTeam)
			{
				marker.m_View.m_Root.SetActive(false);
				continue;
			}

			// ゴールの色を設定
			if (scoringTeam == ETeamType.Red)
			{
				SetMarkerImage(marker.m_View, false);
			}
			else if (scoringTeam == ETeamType.Blue)
			{
				SetMarkerImage(marker.m_View, true);
			}
			else
			{
				SetObjectActiveIfChanged(marker.m_View.m_Root, false);
				continue;
			}

			Vector3 position =
				marker.m_Target.transform.position +
				Vector3.up * m_GoalHeightOffset;

			TargetMarkerScreenProjection projection =
				TargetMarkerAlphaCalculator.ProjectToScreen(
					m_TargetCamera,
					position);

			// 画面中央(エイム照準)からの距離割合に応じて滑らかに透明度を変更する(画面外は1.0)
			float alpha = TargetMarkerAlphaCalculator.CalculateGoalAlpha(
				projection,
				m_GoalMinAlphaRadiusRatio,
				m_GoalFullAlphaRadiusRatio,
				m_GoalMinAlpha);

			// 現在表示しているゴール画像に対応する矢印を選択
			RectTransform selectedArrow =
				marker.m_View.m_Red.activeSelf
				? marker.m_View.m_RedArrow
				: marker.m_View.m_BlueArrow;

			UpdateMarkerPosition(
				marker.m_View.m_Root.transform,
				projection,
				marker.m_View.m_OriginalScale * m_GoalMarkerScale,
				marker.m_View.m_CanvasGroup,
				Mathf.Clamp01(alpha),
				selectedArrow,
				m_GoalArrowOffsets);
		}
	}

	/// <summary>
	/// プレイヤーUIを更新します。
	/// </summary>
	private void UpdatePlayerMarkers()
	{
		MatchManager match = MatchManager.Instance;
		foreach (var pair in m_PlayerMarkers)
		{
			PlayerMarker marker = pair.Value;

			if (marker.m_Target == null ||
				marker.m_View == null)
			{
				continue;
			}

			// 自由練習中でも、まだ個別課題にいる味方は表示しません。
			if (match != null && match.ShouldSeparateTutorialPlayers(
				m_LocalNetworkObject.OwnerClientId, marker.m_OwnerClientId))
			{
				SetObjectActiveIfChanged(marker.m_View.m_Root, false);
				continue;
			}

			// ボールを持っている味方本人のUIを非表示にする
			if (m_HidePlayerMarkerWhenHoldingBall &&
				m_BallController != null &&
				m_BallController.IsSpawned &&
				m_BallController.HasHolder &&
				m_BallController.CurrentHolderId == marker.m_OwnerClientId)
			{
				SetObjectActiveIfChanged(marker.m_View.m_Root, false);
				continue;
			}

			ETeamType team =
				marker.m_Target.Team;

			// 自分と違うチームのプレイヤーUIは表示しない
			if (team != m_LocalProfile.Team)
			{
				SetObjectActiveIfChanged(marker.m_View.m_Root, false);
				continue;
			}

			if (team == ETeamType.Red)
			{
				SetMarkerImage(marker.m_View, true);
			}
			else if (team == ETeamType.Blue)
			{
				SetMarkerImage(marker.m_View, false);
			}
			else
			{
				SetObjectActiveIfChanged(marker.m_View.m_Root, false);
				continue;
			}

			Vector3 position =
				marker.m_Target.transform.position +
				Vector3.up * m_PlayerHeightOffset;

			TargetMarkerScreenProjection projection =
				TargetMarkerAlphaCalculator.ProjectToScreen(
					m_TargetCamera,
					position);

			// プレイヤーとの距離に応じて透明度を計算
			float alpha = CalculateNearAlpha(
				position,
				m_PlayerNearDistance,
				m_PlayerNearAlpha);

			// 現在表示しているプレイヤー画像に対応する矢印を選択
			RectTransform selectedArrow =
				marker.m_View.m_Red.activeSelf
				? marker.m_View.m_RedArrow
				: marker.m_View.m_BlueArrow;

			// プレイヤーUIの位置・透明度・矢印を更新
			UpdateMarkerPosition(
				marker.m_View.m_Root.transform,
				projection,
				marker.m_View.m_OriginalScale * m_PlayerMarkerScale,
				marker.m_View.m_CanvasGroup,
				alpha,
				selectedArrow,
				m_PlayerArrowOffsets);
		}
	}

	/// <summary>
	/// 赤・青の画像を切り替えます。
	/// </summary>
	private void SetMarkerImage(
		MarkerView view,
		bool isRed)
	{
		SetObjectActiveIfChanged(view.m_Blue, !isRed);
		SetObjectActiveIfChanged(view.m_Red, isRed);
	}

	/// <summary>
	/// 投影結果をもとにUIを配置します。
	/// </summary>
	private void UpdateMarkerPosition(
		Transform markerTransform,
		in TargetMarkerScreenProjection projection,
		Vector3 originalScale,
		CanvasGroup canvasGroup = null,
		float alpha = 1f,
		RectTransform directionArrow = null,
		ArrowOffsetSettings arrowOffsets = null)
	{
		if (markerTransform == null)
		{
			return;
		}

		Vector3 screenPosition = projection.ScreenPosition;
		Rect cameraRect = projection.CameraRect;
		bool isBehindCamera = projection.IsBehindCamera;
		bool isOffScreen = projection.IsOffScreen;

		if (isOffScreen && m_HideWhenOffScreen)
		{
			if (directionArrow != null)
			{
				SetObjectActiveIfChanged(directionArrow.gameObject, false);
			}

			SetObjectActiveIfChanged(markerTransform.gameObject, false);
			return;
		}

		bool wasActive = markerTransform.gameObject.activeSelf;
		SetObjectActiveIfChanged(markerTransform.gameObject, true);

		// 画面内では矢印を非表示にして元の位置に戻す
		if (directionArrow != null)
		{
			directionArrow.gameObject.SetActive(isOffScreen);

			if (!isOffScreen &&
				m_ArrowOriginalPositions.TryGetValue(
					directionArrow, out Vector2 originalPosition))
			{
				directionArrow.anchoredPosition = originalPosition;
				directionArrow.localRotation = Quaternion.identity;
			}
		}

		float scaleMultiplier = 1f;

		if (isOffScreen)
		{
			// カメラの後ろにいる対象は、画面中央に対して反対側へ向けます。
			if (isBehindCamera)
			{
				screenPosition.x =
					cameraRect.center.x * 2f - screenPosition.x;

				screenPosition.y =
					cameraRect.center.y * 2f - screenPosition.y;
			}

			float margin = Mathf.Max(0f, m_EdgeMargin);

			// 画面中央から対象へ向かう方向を取得
			Vector2 direction = new Vector2(
				screenPosition.x - cameraRect.center.x,
				screenPosition.y - cameraRect.center.y
			);

			// 画面中央と対象がほぼ同じ位置の場合の対策
			if (direction.sqrMagnitude < 0.001f)
			{
				direction = Vector2.up;
			}

			direction.Normalize();

			// 方向に応じた矢印の位置を取得
			if (directionArrow != null &&
				arrowOffsets != null &&
				m_ArrowOriginalPositions.TryGetValue(
					directionArrow, out Vector2 originalPosition))
			{
				Vector2 offset = Vector2.zero;

				// 横方向のオフセット
				offset += direction.x >= 0f
					? arrowOffsets.m_Right * Mathf.Abs(direction.x)
					: arrowOffsets.m_Left * Mathf.Abs(direction.x);

				// 縦方向のオフセット
				offset += direction.y >= 0f
					? arrowOffsets.m_Up * Mathf.Abs(direction.y)
					: arrowOffsets.m_Down * Mathf.Abs(direction.y);

				// 初期位置にオフセットを加算
				directionArrow.anchoredPosition =
					originalPosition + offset;
			}

			// 上向きの矢印画像を対象方向に合わせて回転
			if (directionArrow != null)
			{
				float angle =
					Mathf.Atan2(direction.y, direction.x)
					* Mathf.Rad2Deg - 90f;

				directionArrow.localRotation =
					Quaternion.Euler(0f, 0f, angle);
			}

			// 画面端までの距離を計算
			float halfWidth =
				cameraRect.width * 0.5f - margin;

			float halfHeight =
				cameraRect.height * 0.5f - margin;

			// 左右・上下それぞれの端までの倍率
			float xScale = Mathf.Abs(direction.x) > 0.001f
				? halfWidth / Mathf.Abs(direction.x)
				: float.MaxValue;

			float yScale = Mathf.Abs(direction.y) > 0.001f
				? halfHeight / Mathf.Abs(direction.y)
				: float.MaxValue;

			// 先に到達する画面端を選択
			float edgeScale = Mathf.Min(xScale, yScale);

			// 画面中央から画面端へ配置
			screenPosition.x =
				cameraRect.center.x + direction.x * edgeScale;

			screenPosition.y =
				cameraRect.center.y + direction.y * edgeScale;

			// 画面外ではUIを縮小
			scaleMultiplier = m_EdgeMarkerScale;
		}

		if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
			m_RootRect,
			screenPosition,
			null,
			out Vector2 localPoint))
		{
			RectTransform markerRect =
				markerTransform as RectTransform;

			int markerId = markerTransform.GetInstanceID();
			bool hasState = m_MarkerSmoothStates.TryGetValue(markerId, out MarkerSmoothState smoothState);
			bool shouldSnap = !wasActive || !hasState || !smoothState.m_HasPosition || smoothState.m_WasOffScreen != isOffScreen || m_PositionSmoothSpeed <= 0f;

			Vector2 targetPosition = localPoint;
			if (!shouldSnap)
			{
				float lerpFactor = 1f - Mathf.Exp(-m_PositionSmoothSpeed * Time.unscaledDeltaTime);
				targetPosition = Vector2.Lerp(smoothState.m_CurrentPosition, localPoint, lerpFactor);
			}

			smoothState.m_HasPosition = true;
			smoothState.m_WasOffScreen = isOffScreen;
			smoothState.m_CurrentPosition = targetPosition;
			m_MarkerSmoothStates[markerId] = smoothState;

			if (markerRect != null && (markerRect.anchoredPosition - targetPosition).sqrMagnitude > 0.001f)
			{
				markerRect.anchoredPosition = targetPosition;
			}
		}

		Vector3 targetScale = originalScale * scaleMultiplier;
		if ((markerTransform.localScale - targetScale).sqrMagnitude > 0.000001f)
		{
			markerTransform.localScale = targetScale;
		}

		// UI全体の透明度を設定
		if (canvasGroup != null)
		{
			canvasGroup.alpha = alpha;
		}
	}

	private static void SetObjectActiveIfChanged(GameObject target, bool active)
	{
		if (target != null && target.activeSelf != active)
		{
			target.SetActive(active);
		}
	}

	/// <summary>
	/// UIをすべて非表示にします。
	/// </summary>
	private void HideAllMarkers()
	{
		SetObjectActiveIfChanged(m_BallRoot, false);

		foreach (var pair in m_GoalMarkers)
		{
			if (pair.Value.m_View != null)
			{
				SetObjectActiveIfChanged(pair.Value.m_View.m_Root, false);
			}
		}

		foreach (var pair in m_PlayerMarkers)
		{
			if (pair.Value.m_View != null)
			{
				SetObjectActiveIfChanged(pair.Value.m_View.m_Root, false);
			}
		}

		m_MarkerSmoothStates.Clear();
	}
}
