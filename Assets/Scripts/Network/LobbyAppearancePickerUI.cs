using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// ロビー画面におけるキャラクターカスタマイズ(モデル選択・カラー選択)UI制御クラス。
/// デフォルト状態ではキャラクリ画面へ入る入口ボタンのみを表示し、
/// 押下後にキャラクリ専用パネル(矢印によるモデル切替・12色パレット・戻るボタン)を表示します。
/// </summary>
public sealed class LobbyAppearancePickerUI : MonoBehaviour
{
	[Serializable]
	public struct ModelOptionItem
	{
		[Tooltip("対象のキャラクターモデル種別(Man / Woman)")]
		[SerializeField] private ECharacterType m_CharacterType;

		[Tooltip("現在選択中のタイプとして表示する画像(UI_ベース選択_TYPE_A / TYPE_B等)")]
		[SerializeField] private Sprite m_TypeDisplaySprite;

		[Tooltip("任意の直接選択用ボタン(未使用時は未割り当て可)")]
		[SerializeField] private Button m_Button;

		[Tooltip("現在選択中であることを示す枠線やチェックマーク(任意)")]
		[SerializeField] private GameObject m_SelectedIndicator;

		public ECharacterType CharacterType { get => m_CharacterType; }
		public Sprite TypeDisplaySprite { get => m_TypeDisplaySprite; }
		public Button OptionButton { get => m_Button; }
		public GameObject SelectedIndicator { get => m_SelectedIndicator; set => m_SelectedIndicator = value; }
	}

	[Serializable]
	public struct ColorOptionItem
	{
		[Tooltip("対象のカラー種別(12色)")]
		[SerializeField] private EHighlightColor m_ColorType;

		[Tooltip("選択用ボタン")]
		[SerializeField] private Button m_Button;

		[Tooltip("カタログのプレビュー色を自動反映するImage(任意)")]
		[SerializeField] private Image m_ColorPreviewImage;

		[Tooltip("現在選択中であることを示す枠線やチェックマーク(任意)")]
		[SerializeField] private GameObject m_SelectedIndicator;

		public EHighlightColor ColorType { get => m_ColorType; }
		public Button OptionButton { get => m_Button; }
		public Image ColorPreviewImage { get => m_ColorPreviewImage; }
		public GameObject SelectedIndicator { get => m_SelectedIndicator; set => m_SelectedIndicator = value; }
	}

	[Serializable]
	public struct TeamThemeSprites
	{
		[Tooltip("入口ボタン(キャラクリ開始)用スプライト")]
		[SerializeField] private Sprite m_EntryButtonSprite;

		[Tooltip("キャラクリ画面内のベースパネル背景スプライト")]
		[SerializeField] private Sprite m_CustomizeBackgroundSprite;

		[Tooltip("モデル切替用矢印スプライト")]
		[SerializeField] private Sprite m_ModelArrowSprite;

		[Tooltip("カラーパレット選択枠用スプライト(任意)")]
		[SerializeField] private Sprite m_ColorFrameSprite;

		public Sprite EntryButtonSprite => m_EntryButtonSprite;
		public Sprite CustomizeBackgroundSprite => m_CustomizeBackgroundSprite;
		public Sprite ModelArrowSprite => m_ModelArrowSprite;
		public Sprite ColorFrameSprite => m_ColorFrameSprite;
	}

	[Header("参照")]
	[SerializeField] private LobbyManager m_LobbyManager;
	[SerializeField] private LobbyUIController m_LobbyUIController;
	[SerializeField] private PlayerAppearanceCatalog m_AppearanceCatalog;
	[SerializeField] private LobbyCharacterDisplayManager m_CharacterDisplayManager;

	[Header("入口ボタン(デフォルト画面用)")]
	[Tooltip("デフォルト画面で表示するキャラクリ入口ルート")]
	[SerializeField] private GameObject m_EntryRoot;
	[Tooltip("キャラクリ画面へ遷移するボタン")]
	[SerializeField] private Button m_OpenCustomizeButton;
	[Tooltip("チーム別スプライトを適用する入口ボタンImage(未設定時はButton.targetGraphicを使用)")]
	[SerializeField] private Image m_OpenCustomizeButtonImage;

	[Header("キャラクリ専用パネル構成")]
	[Tooltip("キャラクリ画面のルートオブジェクト")]
	[SerializeField] private GameObject m_CustomizePanelRoot;
	[Tooltip("キャラクリパネル背景Image(チーム別に切り替え)")]
	[SerializeField] private Image m_CustomizeBackgroundImage;
	[Tooltip("キャラクリ画面からロビーへ戻るボタン")]
	[SerializeField] private Button m_BackButton;

	[Header("モデル選択UI(矢印切替)")]
	[SerializeField] private Button m_PrevModelButton;
	[SerializeField] private Button m_NextModelButton;
	[SerializeField] private Image m_PrevModelArrowImage;
	[SerializeField] private Image m_NextModelArrowImage;
	[SerializeField] private Image m_SelectedModelTypeImage;

	[Header("カラーパレットUI")]
	[Tooltip("カラーパレットの選択枠Image(チーム別に色枠を適用する場合)")]
	[SerializeField] private Image m_SelectedColorFrameImage;
	[Tooltip("有効時、カラーボタンのtargetGraphicにカタログのプレビュー色を乗算します(単色白スプライト用)")]
	[SerializeField] private bool m_TintButtonWithCatalogColor;
	[Tooltip("チェックマーク表示用フォントアセット(NotoSansJP等)")]
	[SerializeField] private TMP_FontAsset m_CheckmarkFontAsset;

	[Header("チーム別UIスプライト設定")]
	[SerializeField] private TeamThemeSprites m_RedTeamTheme;
	[SerializeField] private TeamThemeSprites m_BlueTeamTheme;

	[Header("ローカルプレイヤー追従設定(入口ボタン用)")]
	[Tooltip("有効時、デフォルト状態の入口ボタンをローカルプレイヤーの台座位置へ追従配置します")]
	[SerializeField] private bool m_FollowLocalPlayerInEntryMode;
	[Tooltip("追従移動させるUIルート(入口ボタン親RectTransform)")]
	[SerializeField] private RectTransform m_FollowTargetRoot;
	[Tooltip("Canvas座標系での追従オフセット(X: 左右オフセット, Y: 上下オフセット)")]
	[SerializeField] private Vector2 m_FollowCanvasOffset;
	[Tooltip("Canvas枠外への見切れを防止するための左右余白パディング")]
	[SerializeField] private float m_CanvasMarginX;

	[Header("選択肢リスト")]
	[SerializeField] private ModelOptionItem[] m_ModelOptions;
	[SerializeField] private ColorOptionItem[] m_ColorOptions;

	/// <summary>キャラクリモードの開始・終了時に発火します。</summary>
	public event Action<bool> OnCustomizeModeChanged;

	/// <summary>現在キャラクリ画面を開いているかどうか。</summary>
	public bool IsCustomizing => m_IsCustomizing;

	/// <summary>デフォルト画面時にフォーカス対象となる入口ボタン。</summary>
	public Selectable EntryButtonSelectable => m_OpenCustomizeButton;

	private bool m_IsCustomizing;
	private bool m_CanCustomize;
	private bool m_IsInitialized;
	private LobbyPlayerData m_CurrentLocalPlayer;
	private RectTransform m_CachedCanvasRect;
	private Camera m_CachedUiCamera;
	private Camera m_CachedMainCamera;

	/// <summary>
	/// 初期化処理を行います。LobbyManager参照の注入とイベント登録を実行します。
	/// </summary>
	public void Initialize(LobbyManager lobbyManager)
	{
		if (lobbyManager != null)
		{
			m_LobbyManager = lobbyManager;
		}
		else if (m_LobbyManager == null)
		{
			m_LobbyManager = FindFirstObjectByType<LobbyManager>();
		}

		if (m_CharacterDisplayManager == null)
		{
			m_CharacterDisplayManager = FindFirstObjectByType<LobbyCharacterDisplayManager>();
		}

		ResolveCanvasReferences();

		if (m_IsInitialized)
		{
			return;
		}

		m_IsInitialized = true;
		SetupListeners();
		SetupOptionVisuals();
		ApplyModeVisibility(false, false);
	}

	private void Awake()
	{
		Initialize(m_LobbyManager);
	}

	private void LateUpdate()
	{
		if (m_FollowLocalPlayerInEntryMode && !m_IsCustomizing)
		{
			UpdateFollowUIPosition(m_CurrentLocalPlayer);
		}
	}

	/// <summary>
	/// ローカルプレイヤーの最新状態に合わせてボタンの有効状態、テーマ画像、および選択中表示を更新します。
	/// </summary>
	public void RefreshState(LobbyPlayerData localPlayer, bool canCustomize)
	{
		m_CurrentLocalPlayer = localPlayer;
		m_CanCustomize = canCustomize;

		if (m_OpenCustomizeButton != null)
		{
			m_OpenCustomizeButton.interactable = canCustomize;
		}

		if (m_PrevModelButton != null)
		{
			m_PrevModelButton.interactable = canCustomize;
		}

		if (m_NextModelButton != null)
		{
			m_NextModelButton.interactable = canCustomize;
		}

		// Ready状態や未着席状態に移行した場合は開いているキャラクリを自動で閉じる
		if (!canCustomize && m_IsCustomizing)
		{
			CloseCustomizeMode(false);
		}

		ApplyTeamThemeSprites(localPlayer.Team);
		UpdateModelOptionsState(localPlayer.CharacterType, canCustomize);
		UpdateColorOptionsState(localPlayer.HighlightColor, canCustomize);

		if (m_FollowLocalPlayerInEntryMode && !m_IsCustomizing)
		{
			UpdateFollowUIPosition(localPlayer);
		}
	}

	/// <summary>
	/// キャラクリ画面を開きます。
	/// </summary>
	public void OpenCustomizeMode()
	{
		if (!m_CanCustomize || m_IsCustomizing)
		{
			return;
		}

		ApplyModeVisibility(true, true);
		Canvas.ForceUpdateCanvases();
		UpdateModelOptionsState(m_CurrentLocalPlayer.CharacterType, m_CanCustomize);
		UpdateColorOptionsState(m_CurrentLocalPlayer.HighlightColor, m_CanCustomize);
		OnCustomizeModeChanged?.Invoke(true);
		FocusCustomizeInitialButton();
	}

	/// <summary>
	/// キャラクリ画面を閉じてロビーデフォルト画面へ戻ります。
	/// </summary>
	public void CloseCustomizeMode(bool restoreEntryFocus = true)
	{
		if (!m_IsCustomizing)
		{
			ApplyModeVisibility(false, false);
			return;
		}

		ApplyModeVisibility(false, false);
		OnCustomizeModeChanged?.Invoke(false);

		if (restoreEntryFocus && m_LobbyUIController != null && m_OpenCustomizeButton != null)
		{
			m_LobbyUIController.SetInitialSelectedButton(m_OpenCustomizeButton);
		}
		else
		{
			ClearSelectionIfInsideCustomizePanel();
		}
	}

	/// <summary>
	/// 互換維持用エイリアス: キャラクリ画面を閉じます。
	/// </summary>
	public void ClosePicker()
	{
		CloseCustomizeMode(false);
	}

	/// <summary>
	/// ローカルプレイヤーが立っている台座のワールド座標からScreen座標・Canvasローカル座標へ変換し、入口UIのX座標を追従配置します。
	/// </summary>
	public void UpdateFollowUIPosition(LobbyPlayerData localPlayer)
	{
		if (m_FollowTargetRoot == null || localPlayer.Team == ETeamType.None)
		{
			return;
		}

		if (m_CharacterDisplayManager == null)
		{
			m_CharacterDisplayManager = FindFirstObjectByType<LobbyCharacterDisplayManager>();
			if (m_CharacterDisplayManager == null)
			{
				return;
			}
		}

		if (!m_CharacterDisplayManager.TryGetPlayerSlotWorldPosition(localPlayer.ClientId, out Vector3 worldPos))
		{
			return;
		}

		if (m_CachedMainCamera == null || !m_CachedMainCamera.isActiveAndEnabled)
		{
			m_CachedMainCamera = Camera.main;
		}

		if (m_CachedMainCamera == null)
		{
			return;
		}

		ResolveCanvasReferences();
		if (m_CachedCanvasRect == null)
		{
			return;
		}

		Vector3 screenPoint = m_CachedMainCamera.WorldToScreenPoint(worldPos);
		if (screenPoint.z <= 0.001f)
		{
			return;
		}

		if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
			m_CachedCanvasRect,
			new Vector2(screenPoint.x, screenPoint.y),
			m_CachedUiCamera,
			out Vector2 canvasLocalPoint))
		{
			RectTransform parentRect = m_FollowTargetRoot.parent as RectTransform;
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

			float newX = targetPos.x + m_FollowCanvasOffset.x;
			float newY = m_FollowCanvasOffset.y != 0f ? targetPos.y + m_FollowCanvasOffset.y : m_FollowTargetRoot.anchoredPosition.y;

			float marginX = m_CanvasMarginX > 0f ? m_CanvasMarginX : 20f;
			float halfCanvasWidth = m_CachedCanvasRect.rect.width * 0.5f;
			float halfUIWidth = m_FollowTargetRoot.rect.width * 0.5f;
			float minX = -halfCanvasWidth + halfUIWidth + marginX;
			float maxX = halfCanvasWidth - halfUIWidth - marginX;

			if (minX <= maxX)
			{
				newX = Mathf.Clamp(newX, minX, maxX);
			}

			m_FollowTargetRoot.anchoredPosition = new Vector2(newX, newY);
		}
	}

	private void ResolveCanvasReferences()
	{
		if (m_CachedCanvasRect == null)
		{
			Canvas canvas = GetComponentInParent<Canvas>();
			if (canvas != null)
			{
				m_CachedCanvasRect = canvas.transform as RectTransform;
				m_CachedUiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
			}
		}
	}

	private void SetupListeners()
	{
		if (m_OpenCustomizeButton != null)
		{
			m_OpenCustomizeButton.onClick.AddListener(OpenCustomizeMode);
		}

		if (m_BackButton != null)
		{
			m_BackButton.onClick.AddListener(() => CloseCustomizeMode(true));
		}

		if (m_PrevModelButton != null)
		{
			m_PrevModelButton.onClick.AddListener(() => CycleModelOption(-1));
		}

		if (m_NextModelButton != null)
		{
			m_NextModelButton.onClick.AddListener(() => CycleModelOption(1));
		}

		if (m_ModelOptions != null)
		{
			for (int i = 0; i < m_ModelOptions.Length; i++)
			{
				ECharacterType targetType = m_ModelOptions[i].CharacterType;
				Button button = m_ModelOptions[i].OptionButton;
				if (button != null)
				{
					button.onClick.AddListener(() => HandleModelSelected(targetType));
				}
			}
		}

		if (m_ColorOptions != null)
		{
			for (int i = 0; i < m_ColorOptions.Length; i++)
			{
				EHighlightColor targetColor = m_ColorOptions[i].ColorType;
				Button button = m_ColorOptions[i].OptionButton;
				if (button != null)
				{
					button.onClick.AddListener(() => HandleColorSelected(targetColor));
				}
			}
		}
	}

	private void SetupOptionVisuals()
	{
		EnsureFocusGlow(m_OpenCustomizeButton);
		EnsureFocusGlow(m_PrevModelButton);
		EnsureFocusGlow(m_NextModelButton);
		EnsureFocusGlow(m_BackButton);

		if (m_CustomizeBackgroundImage != null)
		{
			m_CustomizeBackgroundImage.raycastTarget = false;
		}

		if (m_SelectedModelTypeImage != null)
		{
			m_SelectedModelTypeImage.raycastTarget = false;
		}

		if (m_SelectedColorFrameImage != null)
		{
			m_SelectedColorFrameImage.raycastTarget = false;
		}

		SetupModelOptionVisuals();
		SetupColorOptionVisuals();
	}

	private void SetupModelOptionVisuals()
	{
		if (m_ModelOptions == null)
		{
			return;
		}

		for (int i = 0; i < m_ModelOptions.Length; i++)
		{
			Button button = m_ModelOptions[i].OptionButton;
			if (button != null)
			{
				EnsureFocusGlow(button);

				if (m_ModelOptions[i].SelectedIndicator == null)
				{
					GameObject indicator = CreateCheckmarkIndicator(button.transform, "ModelCheckmark");
					m_ModelOptions[i].SelectedIndicator = indicator;
				}
			}
		}
	}

	private void SetupColorOptionVisuals()
	{
		if (m_ColorOptions == null)
		{
			return;
		}

		for (int i = 0; i < m_ColorOptions.Length; i++)
		{
			Color previewColor = Color.white;
			bool hasPreview = m_AppearanceCatalog != null && m_AppearanceCatalog.TryGetPreviewColor(m_ColorOptions[i].ColorType, out previewColor);

			Button button = m_ColorOptions[i].OptionButton;
			if (button != null)
			{
				button.transition = Selectable.Transition.None;

				if (button.targetGraphic is Image buttonImage)
				{
					buttonImage.color = (m_TintButtonWithCatalogColor && hasPreview) ? previewColor : Color.white;
				}

				EnsureFocusGlow(button);

				if (m_ColorOptions[i].SelectedIndicator == null)
				{
					GameObject indicator = CreateCheckmarkIndicator(button.transform, "ColorCheckmark");
					m_ColorOptions[i].SelectedIndicator = indicator;
				}
			}

			Image previewImage = m_ColorOptions[i].ColorPreviewImage;
			if (previewImage != null && hasPreview)
			{
				previewImage.color = previewColor;
			}
		}
	}

	private static void EnsureFocusGlow(Selectable selectable)
	{
		if (selectable != null && !selectable.TryGetComponent<UIFocusGlowOutline>(out _))
		{
			selectable.gameObject.AddComponent<UIFocusGlowOutline>();
		}
	}

	private GameObject CreateCheckmarkIndicator(Transform parent, string objectName)
	{
		GameObject indicatorObj = new GameObject(objectName, typeof(RectTransform));
		indicatorObj.transform.SetParent(parent, false);

		RectTransform rect = indicatorObj.GetComponent<RectTransform>();
		rect.anchorMin = Vector2.zero;
		rect.anchorMax = Vector2.one;
		rect.offsetMin = Vector2.zero;
		rect.offsetMax = Vector2.zero;
		rect.localScale = Vector3.one;

		TextMeshProUGUI tmp = indicatorObj.AddComponent<TextMeshProUGUI>();
		if (m_CheckmarkFontAsset != null)
		{
			tmp.font = m_CheckmarkFontAsset;
		}
		tmp.text = "✓";
		tmp.alignment = TextAlignmentOptions.Center;
		tmp.enableAutoSizing = true;
		tmp.fontSizeMin = 14f;
		tmp.fontSizeMax = 32f;
		tmp.color = Color.white;
		tmp.raycastTarget = false;

		if (!indicatorObj.TryGetComponent<Outline>(out Outline outline))
		{
			outline = indicatorObj.AddComponent<Outline>();
		}
		outline.effectColor = new Color(0f, 0f, 0f, 0.9f);
		outline.effectDistance = new Vector2(2f, -2f);

		indicatorObj.SetActive(false);
		return indicatorObj;
	}

	private void CycleModelOption(int delta)
	{
		if (!m_CanCustomize || m_LobbyManager == null)
		{
			return;
		}

		if (m_ModelOptions == null || m_ModelOptions.Length == 0)
		{
			ECharacterType toggled = m_CurrentLocalPlayer.CharacterType == ECharacterType.Man
				? ECharacterType.Woman
				: ECharacterType.Man;
			m_LobbyManager.SetCharacterType(toggled);
			return;
		}

		int currentIndex = 0;
		for (int i = 0; i < m_ModelOptions.Length; i++)
		{
			if (m_ModelOptions[i].CharacterType == m_CurrentLocalPlayer.CharacterType)
			{
				currentIndex = i;
				break;
			}
		}

		int count = m_ModelOptions.Length;
		int nextIndex = ((currentIndex + delta) % count + count) % count;
		m_LobbyManager.SetCharacterType(m_ModelOptions[nextIndex].CharacterType);
	}

	private void HandleModelSelected(ECharacterType characterType)
	{
		if (!m_CanCustomize || m_LobbyManager == null)
		{
			return;
		}

		m_LobbyManager.SetCharacterType(characterType);
	}

	private void HandleColorSelected(EHighlightColor colorType)
	{
		if (!m_CanCustomize || m_LobbyManager == null)
		{
			return;
		}

		m_LobbyManager.SetHighlightColor(colorType);
	}

	private void ApplyModeVisibility(bool isCustomizing, bool clearEntrySelection)
	{
		m_IsCustomizing = isCustomizing;

		if (clearEntrySelection)
		{
			ClearSelectionIfInsideEntryRoot();
		}

		if (m_EntryRoot != null)
		{
			m_EntryRoot.SetActive(!isCustomizing);
		}
		else if (m_OpenCustomizeButton != null)
		{
			m_OpenCustomizeButton.gameObject.SetActive(!isCustomizing);
		}

		if (m_CustomizePanelRoot != null)
		{
			m_CustomizePanelRoot.SetActive(isCustomizing);
		}
	}

	private void ApplyTeamThemeSprites(ETeamType team)
	{
		TeamThemeSprites theme = team == ETeamType.Red ? m_RedTeamTheme : m_BlueTeamTheme;

		Image entryImage = m_OpenCustomizeButtonImage != null
			? m_OpenCustomizeButtonImage
			: (m_OpenCustomizeButton != null ? m_OpenCustomizeButton.targetGraphic as Image : null);

		if (entryImage != null && theme.EntryButtonSprite != null && entryImage.sprite != theme.EntryButtonSprite)
		{
			entryImage.sprite = theme.EntryButtonSprite;
		}

		if (m_CustomizeBackgroundImage != null &&
			theme.CustomizeBackgroundSprite != null &&
			m_CustomizeBackgroundImage.sprite != theme.CustomizeBackgroundSprite)
		{
			m_CustomizeBackgroundImage.sprite = theme.CustomizeBackgroundSprite;
		}

		if (theme.ModelArrowSprite != null)
		{
			if (m_PrevModelArrowImage != null && m_PrevModelArrowImage.sprite != theme.ModelArrowSprite)
			{
				m_PrevModelArrowImage.sprite = theme.ModelArrowSprite;
			}

			if (m_NextModelArrowImage != null && m_NextModelArrowImage.sprite != theme.ModelArrowSprite)
			{
				m_NextModelArrowImage.sprite = theme.ModelArrowSprite;
			}
		}

		if (m_SelectedColorFrameImage != null &&
			theme.ColorFrameSprite != null &&
			m_SelectedColorFrameImage.sprite != theme.ColorFrameSprite)
		{
			m_SelectedColorFrameImage.sprite = theme.ColorFrameSprite;
		}
	}

	private void UpdateModelOptionsState(ECharacterType selectedType, bool canCustomize)
	{
		if (m_ModelOptions == null)
		{
			return;
		}

		Sprite activeTypeSprite = null;
		for (int i = 0; i < m_ModelOptions.Length; i++)
		{
			ModelOptionItem item = m_ModelOptions[i];
			bool isSelected = item.CharacterType == selectedType;

			if (isSelected && item.TypeDisplaySprite != null)
			{
				activeTypeSprite = item.TypeDisplaySprite;
			}

			if (item.OptionButton != null)
			{
				item.OptionButton.interactable = canCustomize;
			}

			if (item.SelectedIndicator != null)
			{
				item.SelectedIndicator.SetActive(isSelected);
			}
		}

		if (m_SelectedModelTypeImage != null && activeTypeSprite != null && m_SelectedModelTypeImage.sprite != activeTypeSprite)
		{
			m_SelectedModelTypeImage.sprite = activeTypeSprite;
		}
	}

	private void UpdateColorOptionsState(EHighlightColor selectedColor, bool canCustomize)
	{
		if (m_ColorOptions == null)
		{
			return;
		}

		Transform selectedButtonTransform = null;
		for (int i = 0; i < m_ColorOptions.Length; i++)
		{
			ColorOptionItem item = m_ColorOptions[i];
			bool isSelected = item.ColorType == selectedColor;

			if (item.OptionButton != null)
			{
				item.OptionButton.interactable = canCustomize;
				if (isSelected)
				{
					selectedButtonTransform = item.OptionButton.transform;
				}
			}

			if (item.SelectedIndicator != null)
			{
				item.SelectedIndicator.SetActive(isSelected);
			}
		}

		if (m_SelectedColorFrameImage != null)
		{
			bool showFrame = selectedButtonTransform != null;
			if (m_SelectedColorFrameImage.gameObject.activeSelf != showFrame)
			{
				m_SelectedColorFrameImage.gameObject.SetActive(showFrame);
			}

			if (showFrame)
			{
				m_SelectedColorFrameImage.transform.position = selectedButtonTransform.position;
			}
		}
	}

	private void FocusCustomizeInitialButton()
	{
		if (EventSystem.current == null)
		{
			return;
		}

		Selectable target = null;
		if (IsSelectableReady(m_PrevModelButton))
		{
			target = m_PrevModelButton;
		}
		else if (IsSelectableReady(m_NextModelButton))
		{
			target = m_NextModelButton;
		}
		else if (m_ColorOptions != null && m_ColorOptions.Length > 0 && IsSelectableReady(m_ColorOptions[0].OptionButton))
		{
			target = m_ColorOptions[0].OptionButton;
		}
		else if (IsSelectableReady(m_BackButton))
		{
			target = m_BackButton;
		}

		if (target != null)
		{
			EventSystem.current.SetSelectedGameObject(null);
			EventSystem.current.SetSelectedGameObject(target.gameObject);
		}
	}

	private static bool IsSelectableReady(Selectable selectable)
	{
		return selectable != null && selectable.gameObject.activeInHierarchy && selectable.IsInteractable();
	}

	private void ClearSelectionIfInsideEntryRoot()
	{
		if (EventSystem.current == null)
		{
			return;
		}

		GameObject currentSelected = EventSystem.current.currentSelectedGameObject;
		if (currentSelected == null)
		{
			return;
		}

		if ((m_EntryRoot != null && currentSelected.transform.IsChildOf(m_EntryRoot.transform)) ||
			(m_OpenCustomizeButton != null && currentSelected == m_OpenCustomizeButton.gameObject))
		{
			EventSystem.current.SetSelectedGameObject(null);
		}
	}

	private void ClearSelectionIfInsideCustomizePanel()
	{
		if (EventSystem.current == null || m_CustomizePanelRoot == null)
		{
			return;
		}

		GameObject currentSelected = EventSystem.current.currentSelectedGameObject;
		if (currentSelected != null && currentSelected.transform.IsChildOf(m_CustomizePanelRoot.transform))
		{
			EventSystem.current.SetSelectedGameObject(null);
		}
	}
}
