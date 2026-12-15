using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// ロビー画面において、各チームの台座(ペデスタル)上に表示特化キャラクターPrefabを配置・同期制御するマネージャークラス。
/// ネットワークスポーンを行わず、各クライアントがローカルでLobbyPlayersの同期状態を監視して描画を更新します。
/// </summary>
public class LobbyCharacterDisplayManager : MonoBehaviour
{
	public struct SlotDisplayInfo
	{
		private readonly bool m_IsOccupied;
		private readonly ETeamType m_Team;
		private readonly int m_SlotIndex;
		private readonly LobbyPlayerData m_PlayerData;
		private readonly Vector3 m_WorldPosition;
		private readonly Transform m_CustomizeCameraAnchor;

		public bool IsOccupied => m_IsOccupied;
		public ETeamType Team => m_Team;
		public int SlotIndex => m_SlotIndex;
		public LobbyPlayerData PlayerData => m_PlayerData;
		public Vector3 WorldPosition => m_WorldPosition;
		public Transform CustomizeCameraAnchor => m_CustomizeCameraAnchor;

		public SlotDisplayInfo(
			bool isOccupied,
			ETeamType team,
			int slotIndex,
			LobbyPlayerData playerData,
			Vector3 worldPosition,
			Transform customizeCameraAnchor)
		{
			m_IsOccupied = isOccupied;
			m_Team = team;
			m_SlotIndex = slotIndex;
			m_PlayerData = playerData;
			m_WorldPosition = worldPosition;
			m_CustomizeCameraAnchor = customizeCameraAnchor;
		}
	}

	[Serializable]
	public class PedestalSlot
	{
		[Header("配置・トランスフォーム情報")]
		[Tooltip("キャラクターモデルの基準位置(台座のTransform)")]
		[SerializeField] private Transform m_SpawnPoint;

		[Tooltip("台座Transformからの位置オフセット(例: Y+0.1 で台座天面に接地)")]
		[SerializeField] private Vector3 m_PositionOffset;

		[Tooltip("台座Transformからの回転オフセット(例: Y180 で手前のカメラに向ける)")]
		[SerializeField] private Vector3 m_RotationOffset;

		[Header("キャラクリカメラ設定(任意)")]
		[Tooltip("この台座のキャラクリ画面時に移動するカメラ目標Transform(未設定時はLobbyCameraControllerの既定オフセットを使用)")]
		[SerializeField] private Transform m_CustomizeCameraAnchor;

		[Header("台座演出設定(任意)")]
		[Tooltip("台座オブジェクトのRenderer。プレイヤーの着席状態(空席/着席)に応じた点灯・発光演出に使用します")]
		[SerializeField] private Renderer m_PedestalRenderer;

		[Tooltip("プレイヤー着席時に台座へ適用するマテリアル(未設定時はマテリアル変更をスキップ)")]
		[SerializeField] private Material m_OccupiedPedestalMaterial;

		[Tooltip("空席時に台座へ適用するマテリアル(未設定時はマテリアル変更をスキップ)")]
		[SerializeField] private Material m_EmptyPedestalMaterial;

		private LobbyPlayerDisplay m_DisplayInstance;
		private MaterialPropertyBlock m_PedestalPropertyBlock;
		private bool m_IsOccupied;
		private LobbyPlayerData m_LastPlayerData;

		public Transform SpawnPoint { get => m_SpawnPoint; }
		public Transform CustomizeCameraAnchor { get => m_CustomizeCameraAnchor; }
		public Renderer PedestalRenderer { get => m_PedestalRenderer; }
		public bool IsOccupied { get => m_IsOccupied; }
		public LobbyPlayerData LastPlayerData { get => m_LastPlayerData; }

		/// <summary>
		/// キャラクターモデルが配置される目標ワールド座標を取得します。
		/// </summary>
		public Vector3 GetTargetWorldPosition(float modelFootPivotOffset = 0f, float displayScale = 1f)
		{
			if (m_SpawnPoint == null)
			{
				return Vector3.zero;
			}

			float scale = displayScale > 0.001f ? displayScale : 1.0f;
			Vector3 basePos = m_SpawnPoint.position + m_SpawnPoint.TransformDirection(m_PositionOffset);
			if (modelFootPivotOffset > 0.001f)
			{
				basePos += Vector3.up * (modelFootPivotOffset * scale);
			}

			return basePos;
		}

		/// <summary>
		/// スロットのキャラクター表示状態・頭上ネームおよび台座演出を更新します。
		/// </summary>
		public void UpdateDisplay(
			bool isOccupied,
			LobbyPlayerData playerData,
			LobbyPlayerDisplay displayPrefab,
			Color pedestalEmissionColor,
			Color nameTextColor,
			float displayScale,
			float modelFootPivotOffset,
			bool hideWorldNameText,
			Transform parentTransform = null)
		{
			m_IsOccupied = isOccupied;
			m_LastPlayerData = isOccupied ? playerData : default;

			if (m_PedestalPropertyBlock == null)
			{
				m_PedestalPropertyBlock = new MaterialPropertyBlock();
			}

			UpdatePedestalVisual(isOccupied, pedestalEmissionColor);

			if (!isOccupied)
			{
				if (m_DisplayInstance != null && m_DisplayInstance.gameObject.activeSelf)
				{
					m_DisplayInstance.gameObject.SetActive(false);
				}
				return;
			}

			Vector3 targetPos = GetTargetWorldPosition(modelFootPivotOffset, displayScale);
			LobbyPlayerDisplay display = GetOrInstantiateDisplay(displayPrefab, targetPos, parentTransform);
			if (display == null)
			{
				return;
			}

			if (!display.gameObject.activeSelf)
			{
				display.gameObject.SetActive(true);
			}

			display.transform.position = targetPos;
			display.SetDisplayScale(displayScale);
			display.SetNameTextVisible(!hideWorldNameText);
			display.ApplyPlayerData(playerData, nameTextColor);
		}

		/// <summary>
		/// 台座オブジェクトの着席/空席ビジュアル演出を更新します。
		/// </summary>
		private void UpdatePedestalVisual(bool isOccupied, Color emissionColor)
		{
			if (m_PedestalRenderer == null)
			{
				return;
			}

			if (isOccupied && m_OccupiedPedestalMaterial != null)
			{
				m_PedestalRenderer.sharedMaterial = m_OccupiedPedestalMaterial;
			}
			else if (!isOccupied && m_EmptyPedestalMaterial != null)
			{
				m_PedestalRenderer.sharedMaterial = m_EmptyPedestalMaterial;
			}

			m_PedestalRenderer.GetPropertyBlock(m_PedestalPropertyBlock);
			if (isOccupied)
			{
				m_PedestalPropertyBlock.SetColor("_EmissionColor", emissionColor);
				m_PedestalPropertyBlock.SetFloat("_IsOccupied", 1f);
			}
			else
			{
				m_PedestalPropertyBlock.SetColor("_EmissionColor", Color.black);
				m_PedestalPropertyBlock.SetFloat("_IsOccupied", 0f);
			}
			m_PedestalRenderer.SetPropertyBlock(m_PedestalPropertyBlock);
		}

		/// <summary>
		/// スロットに紐づくキャラクター表示用Prefabインスタンスを取得または生成します。
		/// 親TransformとしてCharacterStand(localScale 1,1,1)を指定し、非均等スケールによる歪みを防止します。
		/// </summary>
		private LobbyPlayerDisplay GetOrInstantiateDisplay(
			LobbyPlayerDisplay displayPrefab,
			Vector3 targetPos,
			Transform parentTransform)
		{
			if (m_SpawnPoint == null)
			{
				return null;
			}

			if (m_DisplayInstance == null && displayPrefab != null)
			{
				Quaternion targetRot = m_SpawnPoint.rotation * Quaternion.Euler(m_RotationOffset);
				Transform parent = parentTransform != null ? parentTransform : m_SpawnPoint;
				m_DisplayInstance = Instantiate(displayPrefab, targetPos, targetRot, parent);
			}

			return m_DisplayInstance;
		}

		public void Cleanup()
		{
			if (m_DisplayInstance != null)
			{
				Destroy(m_DisplayInstance.gameObject);
				m_DisplayInstance = null;
			}
			m_IsOccupied = false;
			m_LastPlayerData = default;
		}
	}

	[Header("マネージャー・カタログ参照")]
	[SerializeField] private LobbyManager m_LobbyManager;
	[SerializeField] private PlayerAppearanceCatalog m_AppearanceCatalog;

	[Header("ロビー表示専用プレハブ")]
	[SerializeField] private LobbyPlayerDisplay m_DisplayPlayerPrefab;

	[Header("ロビー表示スケール・頭上ネーム設定")]
	[Tooltip("ロビーでのキャラクター表示スケール(0以下時は1.0として扱います)")]
	[SerializeField] private float m_CharacterDisplayScale;
	[Tooltip("モデル原点から足元までのローカル高さ(スケールに比例して上方向へ接地位置を自動補正します)")]
	[SerializeField] private float m_ModelFootPivotOffset;
	[Tooltip("有効時、3D空間上の頭上ネームを非表示にします(2D UIネームを使用する場合に有効化)")]
	[SerializeField] private bool m_HideWorldNameText;

	[Header("チームRed台座スロット(最大2枠)")]
	[SerializeField] private PedestalSlot[] m_RedSlots;

	[Header("チームBlue台座スロット(最大2枠)")]
	[SerializeField] private PedestalSlot[] m_BlueSlots;

	private readonly List<LobbyPlayerData> m_CachedRedPlayers = new List<LobbyPlayerData>();
	private readonly List<LobbyPlayerData> m_CachedBluePlayers = new List<LobbyPlayerData>();

	public float CharacterDisplayScale => m_CharacterDisplayScale > 0.001f ? m_CharacterDisplayScale : 1.0f;

	private void Awake()
	{
		if (m_LobbyManager == null)
		{
			m_LobbyManager = FindFirstObjectByType<LobbyManager>();
		}
	}

	private void OnEnable()
	{
		if (m_LobbyManager != null)
		{
			m_LobbyManager.OnLobbyDataChanged += RefreshAllPedestals;
		}

		RefreshAllPedestals();
	}

	private void OnDisable()
	{
		if (m_LobbyManager != null)
		{
			m_LobbyManager.OnLobbyDataChanged -= RefreshAllPedestals;
		}
	}

	private void OnDestroy()
	{
		CleanupAllSlots();
	}

	/// <summary>
	/// ロビー参加者データに基づいてすべての台座スロットの表示を更新します。
	/// </summary>
	public void RefreshAllPedestals()
	{
		if (m_LobbyManager == null || NetworkManager.Singleton == null)
		{
			return;
		}

		m_CachedRedPlayers.Clear();
		m_CachedBluePlayers.Clear();

		NetworkList<LobbyPlayerData> players = m_LobbyManager.LobbyPlayers;
		for (int i = 0; i < players.Count; i++)
		{
			LobbyPlayerData p = players[i];
			if (p.Team == ETeamType.Red)
			{
				m_CachedRedPlayers.Add(p);
			}
			else if (p.Team == ETeamType.Blue)
			{
				m_CachedBluePlayers.Add(p);
			}
		}

		UpdateTeamSlots(m_RedSlots, m_CachedRedPlayers, ETeamType.Red);
		UpdateTeamSlots(m_BlueSlots, m_CachedBluePlayers, ETeamType.Blue);
	}

	private void UpdateTeamSlots(PedestalSlot[] slots, List<LobbyPlayerData> teamPlayers, ETeamType team)
	{
		if (slots == null)
		{
			return;
		}

		Color nameTextColor = m_AppearanceCatalog != null
			? m_AppearanceCatalog.GetTeamDisplayColor(team)
			: Color.white;

		float displayScale = CharacterDisplayScale;

		for (int i = 0; i < slots.Length; i++)
		{
			if (slots[i] == null)
			{
				continue;
			}

			bool isOccupied = i < teamPlayers.Count;
			LobbyPlayerData data = isOccupied ? teamPlayers[i] : default;

			Color emissionColor = Color.white;
			if (isOccupied && m_AppearanceCatalog != null && m_AppearanceCatalog.TryGetPreviewColor(data.HighlightColor, out Color previewColor))
			{
				emissionColor = previewColor;
			}

			slots[i].UpdateDisplay(
				isOccupied,
				data,
				m_DisplayPlayerPrefab,
				emissionColor,
				nameTextColor,
				displayScale,
				m_ModelFootPivotOffset,
				m_HideWorldNameText,
				transform);
		}
	}

	/// <summary>
	/// 指定したクライアントIDのプレイヤーが配置されている台座スロットの目標ワールド座標を取得します。
	/// </summary>
	public bool TryGetPlayerSlotWorldPosition(ulong clientId, out Vector3 worldPosition)
	{
		return TryGetPlayerCustomizeTarget(clientId, out worldPosition, out _);
	}

	/// <summary>
	/// 指定したクライアントIDのプレイヤーの台座座標およびキャラクリ用カメラアンカーを取得します。
	/// </summary>
	public bool TryGetPlayerCustomizeTarget(ulong clientId, out Vector3 worldPosition, out Transform customizeCameraAnchor)
	{
		worldPosition = Vector3.zero;
		customizeCameraAnchor = null;

		if (TryFindSlotByClientId(m_RedSlots, m_CachedRedPlayers, clientId, out PedestalSlot redSlot))
		{
			worldPosition = redSlot.GetTargetWorldPosition(m_ModelFootPivotOffset, CharacterDisplayScale);
			customizeCameraAnchor = redSlot.CustomizeCameraAnchor;
			return true;
		}

		if (TryFindSlotByClientId(m_BlueSlots, m_CachedBluePlayers, clientId, out PedestalSlot blueSlot))
		{
			worldPosition = blueSlot.GetTargetWorldPosition(m_ModelFootPivotOffset, CharacterDisplayScale);
			customizeCameraAnchor = blueSlot.CustomizeCameraAnchor;
			return true;
		}

		return false;
	}

	/// <summary>
	/// 現在の全スロット(Red/Blue)の表示情報スナップショットを呼び出し元のリストへ詰めます。
	/// </summary>
	public void CollectSlotStates(List<SlotDisplayInfo> results)
	{
		if (results == null)
		{
			return;
		}

		results.Clear();
		AppendSlotStates(m_RedSlots, ETeamType.Red, m_ModelFootPivotOffset, CharacterDisplayScale, results);
		AppendSlotStates(m_BlueSlots, ETeamType.Blue, m_ModelFootPivotOffset, CharacterDisplayScale, results);
	}

	private static bool TryFindSlotByClientId(
		PedestalSlot[] slots,
		List<LobbyPlayerData> players,
		ulong clientId,
		out PedestalSlot foundSlot)
	{
		foundSlot = null;
		if (slots == null)
		{
			return false;
		}

		for (int i = 0; i < players.Count && i < slots.Length; i++)
		{
			if (players[i].ClientId == clientId && slots[i] != null)
			{
				foundSlot = slots[i];
				return true;
			}
		}

		return false;
	}

	private static void AppendSlotStates(
		PedestalSlot[] slots,
		ETeamType team,
		float modelFootPivotOffset,
		float displayScale,
		List<SlotDisplayInfo> results)
	{
		if (slots == null)
		{
			return;
		}

		for (int i = 0; i < slots.Length; i++)
		{
			PedestalSlot slot = slots[i];
			if (slot == null)
			{
				continue;
			}

			results.Add(new SlotDisplayInfo(
				slot.IsOccupied,
				team,
				i,
				slot.LastPlayerData,
				slot.GetTargetWorldPosition(modelFootPivotOffset, displayScale),
				slot.CustomizeCameraAnchor));
		}
	}

	private void CleanupAllSlots()
	{
		if (m_RedSlots != null)
		{
			for (int i = 0; i < m_RedSlots.Length; i++)
			{
				m_RedSlots[i]?.Cleanup();
			}
		}

		if (m_BlueSlots != null)
		{
			for (int i = 0; i < m_BlueSlots.Length; i++)
			{
				m_BlueSlots[i]?.Cleanup();
			}
		}
	}
}
