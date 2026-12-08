using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ボール・ゴール・プレイヤーの位置を画面上に表示するUIを管理します。
/// </summary>
public class PlayerWorldTargetUI : MonoBehaviour
{
	[Header("ボールUI")]
	[SerializeField] private GameObject m_BallRoot;
	[SerializeField] private GameObject m_BallBlue;
	[SerializeField] private GameObject m_BallRed;
	[SerializeField] private GameObject m_BallNormal;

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

	[Header("更新設定")]
	[Tooltip("対象の検索を行う間隔です（秒）。")]
	[SerializeField] private float m_RefreshInterval = 0.5f;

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
	}

	private void Awake()
	{
		if (m_BallRoot != null)
		{
			m_BallOriginalScale =
				m_BallRoot.transform.localScale;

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
	}

	private void Update()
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
		// ボールは未取得時のみ検索
		if (m_BallController == null)
		{
			m_BallController = FindFirstObjectByType<BallController>();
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
							m_View = view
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

		MarkerView view = new MarkerView
		{
			m_Root = instance,
			m_Blue = blueTransform.gameObject,
			m_Red = redTransform.gameObject,
			m_OriginalScale = instance.transform.localScale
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
			return;
		}

		GameObject selectedImage = m_BallNormal;

		if (m_BallController.HasHolder)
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

		UpdateMarkerPosition(
			m_BallRoot.transform,
			position,
			m_BallOriginalScale * m_BallMarkerScale);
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
	/// ゴールUIを更新します。
	/// </summary>
	private void UpdateGoalMarkers()
	{
		foreach (var pair in m_GoalMarkers)
		{
			GoalMarker marker = pair.Value;

			if (marker.m_Target == null ||
				marker.m_View == null)
			{
				continue;
			}

			ETeamType team =
				marker.m_Target.ScoringTeam;

			// ScoringTeamは得点を獲得するチームなので、
			// ゴールUIは反対チームの色にします。
			if (team == ETeamType.Red)
			{
				// 赤チームが得点するゴール → 青チーム側のゴール
				SetMarkerImage(marker.m_View, false);
			}
			else if (team == ETeamType.Blue)
			{
				// 青チームが得点するゴール → 赤チーム側のゴール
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

			UpdateMarkerPosition(
				marker.m_View.m_Root.transform,
				position,
				marker.m_View.m_OriginalScale * m_GoalMarkerScale);
		}
	}

	/// <summary>
	/// プレイヤーUIを更新します。
	/// </summary>
	private void UpdatePlayerMarkers()
	{
		foreach (var pair in m_PlayerMarkers)
		{
			PlayerMarker marker = pair.Value;

			if (marker.m_Target == null ||
				marker.m_View == null)
			{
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

			UpdateMarkerPosition(
				marker.m_View.m_Root.transform,
				position,
				marker.m_View.m_OriginalScale * m_PlayerMarkerScale);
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
	/// ワールド座標を画面座標に変換してUIを配置します。
	/// </summary>
	private void UpdateMarkerPosition(
		Transform markerTransform,
		Vector3 worldPosition,
		Vector3 originalScale)
	{
		if (markerTransform == null)
		{
			return;
		}

		Vector3 screenPosition =
			m_TargetCamera.WorldToScreenPoint(worldPosition);

		Rect cameraRect =
			m_TargetCamera.pixelRect;

		bool isBehindCamera =
			screenPosition.z <= 0f;

		bool isOutsideScreen =
			screenPosition.x < cameraRect.xMin ||
			screenPosition.x > cameraRect.xMax ||
			screenPosition.y < cameraRect.yMin ||
			screenPosition.y > cameraRect.yMax;

		bool isOffScreen =
			isBehindCamera || isOutsideScreen;

		if (isOffScreen && m_HideWhenOffScreen)
		{
			SetObjectActiveIfChanged(markerTransform.gameObject, false);
			return;
		}

		SetObjectActiveIfChanged(markerTransform.gameObject, true);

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

			// 画面の左右どちらに表示するか判定
			bool showOnRight =
				screenPosition.x >= cameraRect.center.x;

			// 左右の表示位置を決定
			screenPosition.x = showOnRight
				? cameraRect.xMax - margin
				: cameraRect.xMin + margin;

			// 上下方向は画面内に収める
			screenPosition.y = Mathf.Clamp(
				screenPosition.y,
				cameraRect.yMin + margin,
				cameraRect.yMax - margin);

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

			if (markerRect != null && (markerRect.anchoredPosition - localPoint).sqrMagnitude > 0.001f)
			{
				markerRect.anchoredPosition = localPoint;
			}
		}

		Vector3 targetScale = originalScale * scaleMultiplier;
		if ((markerTransform.localScale - targetScale).sqrMagnitude > 0.000001f)
		{
			markerTransform.localScale = targetScale;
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
	}
}
