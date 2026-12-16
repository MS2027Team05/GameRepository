using System;
using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ロビー画面上の最大4人のプレイヤーに対応する2D UIネームプレート(チーム背景画像+名前テキスト)を管理し、
/// 3D空間の台座ワールド座標をスクリーン/Canvas座標へ投影して追従配置するクラス。
/// </summary>
public sealed class LobbyPlayerNameOverlayUI : MonoBehaviour
{
	[Serializable]
	public struct NamePlateSlot
	{
		[Tooltip("対応するチーム(Red / Blue)")]
		[SerializeField] private ETeamType m_Team;
		[Tooltip("チーム内の台座インデックス(0または1)")]
		[SerializeField] private int m_SlotIndex;
		[SerializeField] private GameObject m_Root;
		[SerializeField] private RectTransform m_RectTransform;
		[SerializeField] private Image m_BackgroundImage;
		[SerializeField] private TMP_Text m_NameText;
		[Tooltip("準備完了表示の親オブジェクト(背景とアイコンをまとめて表示切替する場合・任意)")]
		[SerializeField] private GameObject m_ReadyStatusRoot;
		[Tooltip("準備完了表示の背景Image")]
		[SerializeField] private Image m_ReadyStatusBackgroundImage;
		[Tooltip("準備完了を示すアイコンImage")]
		[SerializeField] private Image m_ReadyStatusIconImage;

		public ETeamType Team => m_Team;
		public int SlotIndex => m_SlotIndex;
		public GameObject Root => m_Root;
		public RectTransform RectTransform => m_RectTransform;
		public Image BackgroundImage => m_BackgroundImage;
		public TMP_Text NameText => m_NameText;
		public GameObject ReadyStatusRoot => m_ReadyStatusRoot;
		public Image ReadyStatusBackgroundImage => m_ReadyStatusBackgroundImage;
		public Image ReadyStatusIconImage => m_ReadyStatusIconImage;
	}

	private const float m_MinScaleEpsilon = 0.001f;

	[Header("マネージャー参照")]
	[SerializeField] private LobbyCharacterDisplayManager m_CharacterDisplayManager;

	[Header("ネームプレート背景スプライト(チーム別)")]
	[SerializeField] private Sprite m_RedBackgroundSprite;
	[SerializeField] private Sprite m_BlueBackgroundSprite;

	[Header("準備完了表示設定(アイコン共通・背景チーム別)")]
	[Tooltip("準備完了時に表示するアイコンSprite")]
	[SerializeField] private Sprite m_ReadyIconSprite;
	[Tooltip("未完了時に表示するアイコンSprite(任意。未設定かつ背景維持時はアイコンのみ非表示)")]
	[SerializeField] private Sprite m_NotReadyIconSprite;
	[Tooltip("Redチームの準備状態表示背景Sprite(Ready / NotReady共通)")]
	[SerializeField] private Sprite m_RedReadyBackgroundSprite;
	[Tooltip("Blueチームの準備状態表示背景Sprite(Ready / NotReady共通)")]
	[SerializeField] private Sprite m_BlueReadyBackgroundSprite;
	[Tooltip("有効時、準備未完了プレイヤーのReady表示ルートごと非表示にします")]
	[SerializeField] private bool m_HideReadyStatusWhenNotReady;

	[Header("ネームプレートスロット(Red 0,1 / Blue 0,1)")]
	[SerializeField] private NamePlateSlot[] m_NamePlateSlots;

	[Header("座標投影・オフセット設定")]
	[Tooltip("台座の目標ワールド座標からのオフセット(頭上や足元への高さ調整用)")]
	[SerializeField] private Vector3 m_WorldPositionOffset;
	[Tooltip("有効時、WorldPositionOffsetのY成分をキャラクター表示スケールに乗算します")]
	[SerializeField] private bool m_ScaleWorldOffsetWithCharacter;
	[Tooltip("Canvas座標系での追加オフセット")]
	[SerializeField] private Vector2 m_CanvasOffset;
	[Tooltip("Canvas左右端への見切れ防止パディング")]
	[SerializeField] private float m_CanvasMarginX;

	private readonly List<LobbyCharacterDisplayManager.SlotDisplayInfo> m_SlotBuffer =
		new List<LobbyCharacterDisplayManager.SlotDisplayInfo>(4);

	private RectTransform m_CachedCanvasRect;
	private Camera m_CachedUiCamera;
	private Camera m_CachedMainCamera;
	private bool m_IsOverlayVisible = true;

	private void Awake()
	{
		if (m_CharacterDisplayManager == null)
		{
			m_CharacterDisplayManager = FindFirstObjectByType<LobbyCharacterDisplayManager>();
		}

		ResolveCanvasReferences();
		ConfigureNonRaycastVisuals();
		HideAllPlates();
	}

	private void LateUpdate()
	{
		UpdateAllNamePlates();
	}

	/// <summary>
	/// ロビー状態(タイトル表示中・ロード中・切断時など)に応じて2Dネーム全体の表示/非表示を切り替えます。
	/// </summary>
	public void SetOverlayVisible(bool visible)
	{
		m_IsOverlayVisible = visible;
		if (!visible)
		{
			HideAllPlates();
		}
		else
		{
			UpdateAllNamePlates();
		}
	}

	private void UpdateAllNamePlates()
	{
		if (!m_IsOverlayVisible || m_NamePlateSlots == null || m_NamePlateSlots.Length == 0)
		{
			return;
		}

		if (m_CharacterDisplayManager == null)
		{
			m_CharacterDisplayManager = FindFirstObjectByType<LobbyCharacterDisplayManager>();
			if (m_CharacterDisplayManager == null)
			{
				HideAllPlates();
				return;
			}
		}

		Camera mainCam = ResolveMainCamera();
		ResolveCanvasReferences();
		if (mainCam == null || m_CachedCanvasRect == null)
		{
			HideAllPlates();
			return;
		}

		m_CharacterDisplayManager.CollectSlotStates(m_SlotBuffer);

		float charScale = m_ScaleWorldOffsetWithCharacter
			? m_CharacterDisplayManager.CharacterDisplayScale
			: 1.0f;

		Vector3 scaledWorldOffset = m_WorldPositionOffset;
		scaledWorldOffset.y *= charScale;

		for (int i = 0; i < m_NamePlateSlots.Length; i++)
		{
			NamePlateSlot plate = m_NamePlateSlots[i];
			if (plate.Root == null)
			{
				continue;
			}

			if (!TryFindSlotState(plate.Team, plate.SlotIndex, out LobbyCharacterDisplayManager.SlotDisplayInfo info) ||
				!info.IsOccupied)
			{
				SetPlateActive(plate.Root, false);
				continue;
			}

			Vector3 worldPos = info.WorldPosition + scaledWorldOffset;
			Vector3 screenPoint = mainCam.WorldToScreenPoint(worldPos);
			if (screenPoint.z <= m_MinScaleEpsilon)
			{
				SetPlateActive(plate.Root, false);
				continue;
			}

			if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
				m_CachedCanvasRect,
				new Vector2(screenPoint.x, screenPoint.y),
				m_CachedUiCamera,
				out Vector2 canvasLocalPoint))
			{
				SetPlateActive(plate.Root, false);
				continue;
			}

			SetPlateActive(plate.Root, true);
			ApplyPlateVisuals(plate, info);
			PositionPlate(plate.RectTransform, canvasLocalPoint);
		}
	}

	private bool TryFindSlotState(
		ETeamType team,
		int slotIndex,
		out LobbyCharacterDisplayManager.SlotDisplayInfo result)
	{
		for (int i = 0; i < m_SlotBuffer.Count; i++)
		{
			LobbyCharacterDisplayManager.SlotDisplayInfo item = m_SlotBuffer[i];
			if (item.Team == team && item.SlotIndex == slotIndex)
			{
				result = item;
				return true;
			}
		}

		result = default;
		return false;
	}

	private void ApplyPlateVisuals(NamePlateSlot plate, LobbyCharacterDisplayManager.SlotDisplayInfo info)
	{
		if (plate.BackgroundImage != null)
		{
			Sprite targetSprite = info.Team == ETeamType.Red
				? m_RedBackgroundSprite
				: m_BlueBackgroundSprite;

			if (targetSprite != null && plate.BackgroundImage.sprite != targetSprite)
			{
				plate.BackgroundImage.sprite = targetSprite;
			}
		}

		if (plate.NameText != null)
		{
			string targetName = info.PlayerData.PlayerName.ToString();
			if (plate.NameText.text != targetName)
			{
				plate.NameText.text = targetName;
			}
		}

		ApplyReadyStatusVisuals(plate, info.Team, info.PlayerData.IsReady);
	}

	private void ApplyReadyStatusVisuals(NamePlateSlot plate, ETeamType team, bool isReady)
	{
		bool showReadyRoot = isReady || !m_HideReadyStatusWhenNotReady;
		if (plate.ReadyStatusRoot != null && plate.ReadyStatusRoot.activeSelf != showReadyRoot)
		{
			plate.ReadyStatusRoot.SetActive(showReadyRoot);
		}

		if (plate.ReadyStatusBackgroundImage != null)
		{
			Sprite bgSprite = team == ETeamType.Red
				? m_RedReadyBackgroundSprite
				: m_BlueReadyBackgroundSprite;
			if (bgSprite != null && plate.ReadyStatusBackgroundImage.sprite != bgSprite)
			{
				plate.ReadyStatusBackgroundImage.sprite = bgSprite;
			}

			if (plate.ReadyStatusBackgroundImage.enabled != showReadyRoot)
			{
				plate.ReadyStatusBackgroundImage.enabled = showReadyRoot;
			}
		}

		if (plate.ReadyStatusIconImage != null)
		{
			Sprite iconSprite = isReady ? m_ReadyIconSprite : m_NotReadyIconSprite;
			if (iconSprite != null && plate.ReadyStatusIconImage.sprite != iconSprite)
			{
				plate.ReadyStatusIconImage.sprite = iconSprite;
			}

			bool showIcon = showReadyRoot && (isReady || m_NotReadyIconSprite != null);
			if (plate.ReadyStatusIconImage.enabled != showIcon)
			{
				plate.ReadyStatusIconImage.enabled = showIcon;
			}
		}
	}

	private void PositionPlate(RectTransform plateRect, Vector2 canvasLocalPoint)
	{
		if (plateRect == null || m_CachedCanvasRect == null)
		{
			return;
		}

		RectTransform parentRect = plateRect.parent as RectTransform;
		Vector2 targetPos;
		if (parentRect != null && parentRect != m_CachedCanvasRect)
		{
			Vector3 worldCanvasPoint = m_CachedCanvasRect.TransformPoint(canvasLocalPoint);
			targetPos = parentRect.InverseTransformPoint(worldCanvasPoint);
		}
		else
		{
			targetPos = canvasLocalPoint;
		}

		float posX = targetPos.x + m_CanvasOffset.x;
		float posY = targetPos.y + m_CanvasOffset.y;

		if (m_CanvasMarginX > 0f)
		{
			float halfCanvasWidth = m_CachedCanvasRect.rect.width * 0.5f;
			float halfPlateWidth = plateRect.rect.width * 0.5f;
			float minX = -halfCanvasWidth + halfPlateWidth + m_CanvasMarginX;
			float maxX = halfCanvasWidth - halfPlateWidth - m_CanvasMarginX;
			if (minX <= maxX)
			{
				posX = Mathf.Clamp(posX, minX, maxX);
			}
		}

		plateRect.anchoredPosition = new Vector2(posX, posY);
	}

	private void ConfigureNonRaycastVisuals()
	{
		if (m_NamePlateSlots == null)
		{
			return;
		}

		for (int i = 0; i < m_NamePlateSlots.Length; i++)
		{
			NamePlateSlot plate = m_NamePlateSlots[i];
			if (plate.BackgroundImage != null)
			{
				plate.BackgroundImage.raycastTarget = false;
			}

			if (plate.NameText != null)
			{
				plate.NameText.raycastTarget = false;
			}

			if (plate.ReadyStatusBackgroundImage != null)
			{
				plate.ReadyStatusBackgroundImage.raycastTarget = false;
			}

			if (plate.ReadyStatusIconImage != null)
			{
				plate.ReadyStatusIconImage.raycastTarget = false;
			}
		}
	}

	private void HideAllPlates()
	{
		if (m_NamePlateSlots == null)
		{
			return;
		}

		for (int i = 0; i < m_NamePlateSlots.Length; i++)
		{
			SetPlateActive(m_NamePlateSlots[i].Root, false);
		}
	}

	private static void SetPlateActive(GameObject plateRoot, bool active)
	{
		if (plateRoot != null && plateRoot.activeSelf != active)
		{
			plateRoot.SetActive(active);
		}
	}

	private void ResolveCanvasReferences()
	{
		if (m_CachedCanvasRect != null)
		{
			return;
		}

		Canvas canvas = GetComponentInParent<Canvas>();
		if (canvas != null)
		{
			m_CachedCanvasRect = canvas.transform as RectTransform;
			m_CachedUiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
		}
	}

	private Camera ResolveMainCamera()
	{
		if (m_CachedMainCamera == null || !m_CachedMainCamera.isActiveAndEnabled)
		{
			m_CachedMainCamera = Camera.main;
		}

		return m_CachedMainCamera;
	}
}
