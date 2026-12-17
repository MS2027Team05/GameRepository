using System;
using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Serialization;
using UnityEngine.UI;

/// <summary>
/// ロビー画面上の最大4人のプレイヤーに対応する2D UIネームプレート(チーム背景画像+名前テキスト+Ready表示/操作)を管理し、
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
		[Tooltip("準備状態表示の親オブジェクト(任意)")]
		[SerializeField] private GameObject m_ReadyStatusRoot;
		[Tooltip("準備状態表示Image(自他およびReady状態に応じた画像を表示)")]
		[SerializeField] private Image m_ReadyStatusBackgroundImage;
		[Tooltip("自スロットのReady切替用Button")]
		[SerializeField] private Button m_ReadyButton;

		public ETeamType Team => m_Team;
		public int SlotIndex => m_SlotIndex;
		public GameObject Root => m_Root;
		public RectTransform RectTransform => m_RectTransform;
		public Image BackgroundImage => m_BackgroundImage;
		public TMP_Text NameText => m_NameText;
		public GameObject ReadyStatusRoot => m_ReadyStatusRoot;
		public Image ReadyStatusBackgroundImage => m_ReadyStatusBackgroundImage;
		public Button ReadyButton => m_ReadyButton;
	}

	private const float m_MinScaleEpsilon = 0.001f;

	[Header("マネージャー参照")]
	[SerializeField] private LobbyCharacterDisplayManager m_CharacterDisplayManager;

	[Header("ネームプレート背景スプライト(チーム別)")]
	[SerializeField] private Sprite m_RedBackgroundSprite;
	[SerializeField] private Sprite m_BlueBackgroundSprite;

	[Header("準備状態表示スプライト(チーム別・統合画像/背景画像)")]
	[Tooltip("Redチーム・自プレイヤー未Ready時の統合画像(未Ready文言+背景)")]
	[SerializeField] private Sprite m_RedLocalNotReadySprite;
	[Tooltip("Redチーム・他プレイヤー未Ready時の背景のみ画像")]
	[FormerlySerializedAs("m_RedReadyBackgroundSprite")]
	[SerializeField] private Sprite m_RedOtherNotReadySprite;
	[Tooltip("Redチーム・Ready時の統合画像(Ready文言+背景・自他共通)")]
	[SerializeField] private Sprite m_RedReadySprite;
	[Tooltip("Blueチーム・自プレイヤー未Ready時の統合画像(未Ready文言+背景)")]
	[SerializeField] private Sprite m_BlueLocalNotReadySprite;
	[Tooltip("Blueチーム・他プレイヤー未Ready時の背景のみ画像")]
	[FormerlySerializedAs("m_BlueReadyBackgroundSprite")]
	[SerializeField] private Sprite m_BlueOtherNotReadySprite;
	[Tooltip("Blueチーム・Ready時の統合画像(Ready文言+背景・自他共通)")]
	[SerializeField] private Sprite m_BlueReadySprite;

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
	[Tooltip("有効時、Y座標は3D投影を使わず固定基準Yを使用します(奥行き差による高さズレ防止)")]
	[SerializeField] private bool m_UseFixedCanvasY;
	[Tooltip("固定基準Y(Canvasローカル座標、CanvasOffset.y加算前)")]
	[SerializeField] private float m_FixedCanvasY;

	public event Action OnLocalReadyButtonClicked;

	private readonly List<LobbyCharacterDisplayManager.SlotDisplayInfo> m_SlotBuffer =
		new List<LobbyCharacterDisplayManager.SlotDisplayInfo>(4);

	private RectTransform m_CachedCanvasRect;
	private Camera m_CachedUiCamera;
	private Camera m_CachedMainCamera;
	private Button m_CurrentLocalReadyButton;
	private int m_CurrentLocalSlotIndex = -1;
	private bool m_IsOverlayVisible = true;

	private void Awake()
	{
		if (m_CharacterDisplayManager == null)
		{
			m_CharacterDisplayManager = FindFirstObjectByType<LobbyCharacterDisplayManager>();
		}

		ResolveCanvasReferences();
		ConfigureNonRaycastVisuals();
		SetupReadyButtons();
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

	/// <summary>
	/// 現在ローカルプレイヤーが着席しているスロットのReady切替Buttonを取得します。
	/// </summary>
	public Button GetLocalReadyButton()
	{
		if (!m_IsOverlayVisible || m_NamePlateSlots == null)
		{
			return null;
		}

		if (m_CurrentLocalReadyButton != null &&
			m_CurrentLocalReadyButton.gameObject.activeInHierarchy &&
			m_CurrentLocalReadyButton.IsInteractable())
		{
			return m_CurrentLocalReadyButton;
		}

		for (int i = 0; i < m_NamePlateSlots.Length; i++)
		{
			NamePlateSlot plate = m_NamePlateSlots[i];
			if (plate.Root != null &&
				plate.Root.activeInHierarchy &&
				plate.ReadyButton != null &&
				plate.ReadyButton.IsInteractable())
			{
				return plate.ReadyButton;
			}
		}

		return null;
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

		bool hasNetwork = NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;
		ulong localClientId = hasNetwork ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;
		bool isLocalSpectator = IsLocalSpectator();

		Button previousLocalButton = m_CurrentLocalReadyButton;
		Button nextLocalButton = null;
		int nextLocalSlotIndex = -1;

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
				SetSlotReadyInteraction(plate, false);
				SetPlateActive(plate.Root, false);
				continue;
			}

			Vector3 worldPos = info.WorldPosition + scaledWorldOffset;
			Vector3 screenPoint = mainCam.WorldToScreenPoint(worldPos);
			if (screenPoint.z <= m_MinScaleEpsilon)
			{
				SetSlotReadyInteraction(plate, false);
				SetPlateActive(plate.Root, false);
				continue;
			}

			if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
				m_CachedCanvasRect,
				new Vector2(screenPoint.x, screenPoint.y),
				m_CachedUiCamera,
				out Vector2 canvasLocalPoint))
			{
				SetSlotReadyInteraction(plate, false);
				SetPlateActive(plate.Root, false);
				continue;
			}

			bool isLocalSlot = hasNetwork &&
				!isLocalSpectator &&
				info.PlayerData.Team != ETeamType.Spectator &&
				info.PlayerData.ClientId == localClientId;

			SetPlateActive(plate.Root, true);
			ApplyPlateVisuals(plate, info, isLocalSlot);
			PositionPlate(plate.RectTransform, canvasLocalPoint);

			if (isLocalSlot && plate.ReadyButton != null)
			{
				nextLocalButton = plate.ReadyButton;
				nextLocalSlotIndex = i;
			}
		}

		m_CurrentLocalSlotIndex = nextLocalSlotIndex;
		m_CurrentLocalReadyButton = nextLocalButton;
		SyncSelectionAfterSlotUpdate(previousLocalButton, nextLocalButton);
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

	private void ApplyPlateVisuals(NamePlateSlot plate, LobbyCharacterDisplayManager.SlotDisplayInfo info, bool isLocalSlot)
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

		ApplyReadyStatusVisuals(plate, info.Team, info.PlayerData.IsReady, isLocalSlot);
	}

	private void ApplyReadyStatusVisuals(NamePlateSlot plate, ETeamType team, bool isReady, bool isLocalSlot)
	{
		if (plate.ReadyStatusRoot != null && !plate.ReadyStatusRoot.activeSelf)
		{
			plate.ReadyStatusRoot.SetActive(true);
		}

		if (plate.ReadyStatusBackgroundImage != null)
		{
			Sprite targetSprite = ResolveReadyStatusSprite(team, isReady, isLocalSlot);
			if (targetSprite != null && plate.ReadyStatusBackgroundImage.sprite != targetSprite)
			{
				plate.ReadyStatusBackgroundImage.sprite = targetSprite;
			}

			if (!plate.ReadyStatusBackgroundImage.enabled)
			{
				plate.ReadyStatusBackgroundImage.enabled = true;
			}
		}

		SetSlotReadyInteraction(plate, isLocalSlot);
	}

	private Sprite ResolveReadyStatusSprite(ETeamType team, bool isReady, bool isLocalSlot)
	{
		bool isRed = team == ETeamType.Red;
		if (isReady)
		{
			return isRed ? m_RedReadySprite : m_BlueReadySprite;
		}

		if (isLocalSlot)
		{
			return isRed ? m_RedLocalNotReadySprite : m_BlueLocalNotReadySprite;
		}

		return isRed ? m_RedOtherNotReadySprite : m_BlueOtherNotReadySprite;
	}

	private void SetupReadyButtons()
	{
		if (m_NamePlateSlots == null)
		{
			return;
		}

		for (int i = 0; i < m_NamePlateSlots.Length; i++)
		{
			NamePlateSlot plate = m_NamePlateSlots[i];
			SetSlotReadyInteraction(plate, false);

			if (plate.ReadyButton == null)
			{
				continue;
			}

			EnsureFocusGlow(plate.ReadyButton);
			int capturedSlotIndex = i;
			plate.ReadyButton.onClick.AddListener(() => HandleSlotReadyButtonClicked(capturedSlotIndex));
		}
	}

	private void HandleSlotReadyButtonClicked(int slotIndex)
	{
		if (!m_IsOverlayVisible || slotIndex != m_CurrentLocalSlotIndex)
		{
			return;
		}

		OnLocalReadyButtonClicked?.Invoke();
	}

	private static void SetSlotReadyInteraction(NamePlateSlot plate, bool isInteractable)
	{
		if (plate.ReadyStatusBackgroundImage != null &&
			plate.ReadyStatusBackgroundImage.raycastTarget != isInteractable)
		{
			plate.ReadyStatusBackgroundImage.raycastTarget = isInteractable;
		}

		if (plate.ReadyButton == null)
		{
			return;
		}

		if (plate.ReadyButton.targetGraphic != null &&
			plate.ReadyButton.targetGraphic != plate.ReadyStatusBackgroundImage &&
			plate.ReadyButton.targetGraphic.raycastTarget != isInteractable)
		{
			plate.ReadyButton.targetGraphic.raycastTarget = isInteractable;
		}

		if (plate.ReadyButton.interactable != isInteractable)
		{
			plate.ReadyButton.interactable = isInteractable;
		}

		Navigation nav = plate.ReadyButton.navigation;
		Navigation.Mode targetMode = isInteractable ? Navigation.Mode.Automatic : Navigation.Mode.None;
		if (nav.mode != targetMode)
		{
			nav.mode = targetMode;
			plate.ReadyButton.navigation = nav;
		}

		if (!isInteractable && plate.ReadyButton.TryGetComponent<UIFocusGlowOutline>(out UIFocusGlowOutline glow))
		{
			glow.SetFocusState(false);
		}
	}

	private static void EnsureFocusGlow(Selectable selectable)
	{
		if (selectable != null && !selectable.TryGetComponent<UIFocusGlowOutline>(out _))
		{
			selectable.gameObject.AddComponent<UIFocusGlowOutline>();
		}
	}

	private static bool IsLocalSpectator()
	{
		if (SpectatorDisplayManager.IsLocalSpectator)
		{
			return true;
		}

		bool isServer = NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
		return isServer && !NetworkConnectManager.IsPlayerHost;
	}

	private static void SyncSelectionAfterSlotUpdate(Button previousLocalButton, Button nextLocalButton)
	{
		if (EventSystem.current == null || previousLocalButton == nextLocalButton)
		{
			return;
		}

		if (previousLocalButton != null &&
			EventSystem.current.currentSelectedGameObject == previousLocalButton.gameObject)
		{
			GameObject target = nextLocalButton != null &&
				nextLocalButton.gameObject.activeInHierarchy &&
				nextLocalButton.IsInteractable()
				? nextLocalButton.gameObject
				: null;
			EventSystem.current.SetSelectedGameObject(target);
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

		float baseY = m_UseFixedCanvasY ? m_FixedCanvasY : targetPos.y;
		float posX = targetPos.x + m_CanvasOffset.x;
		float posY = baseY + m_CanvasOffset.y;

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
		}
	}

	private void HideAllPlates()
	{
		m_CurrentLocalSlotIndex = -1;
		m_CurrentLocalReadyButton = null;

		if (m_NamePlateSlots == null)
		{
			return;
		}

		GameObject selectedObject = EventSystem.current != null
			? EventSystem.current.currentSelectedGameObject
			: null;

		for (int i = 0; i < m_NamePlateSlots.Length; i++)
		{
			NamePlateSlot plate = m_NamePlateSlots[i];
			if (selectedObject != null &&
				plate.ReadyButton != null &&
				selectedObject == plate.ReadyButton.gameObject)
			{
				EventSystem.current.SetSelectedGameObject(null);
				selectedObject = null;
			}

			SetSlotReadyInteraction(plate, false);
			SetPlateActive(plate.Root, false);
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
