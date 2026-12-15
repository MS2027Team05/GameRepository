using System;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ロビー画面におけるキャラクターモデル選択(TYPE A / TYPE B)UI制御クラス。
/// 4人のキャラクター全体が見えている状態で、ローカルプレイヤーの足元に追従してモデル切替バーを表示します。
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

		public ECharacterType CharacterType => m_CharacterType;
		public Sprite TypeDisplaySprite => m_TypeDisplaySprite;
	}

	[Serializable]
	public struct TeamThemeSprites
	{
		[Tooltip("モデル切替用矢印スプライト")]
		[SerializeField] private Sprite m_ModelArrowSprite;

		public Sprite ModelArrowSprite => m_ModelArrowSprite;
	}

	private const float m_DefaultArrowNudgeDistance = 6.0f;
	private const float m_DefaultArrowNudgeDuration = 0.7f;
	private const float m_DefaultTypePunchScale = 0.14f;
	private const float m_DefaultTypePunchDuration = 0.22f;
	private const float m_DefaultCanvasMarginX = 20.0f;

	[Header("参照")]
	[SerializeField] private LobbyManager m_LobbyManager;
	[SerializeField] private LobbyCharacterDisplayManager m_CharacterDisplayManager;

	[Header("モデル選択UI(常時表示・矢印切替)")]
	[SerializeField] private GameObject m_ModelPickerRoot;
	[SerializeField] private Button m_PrevModelButton;
	[SerializeField] private Button m_NextModelButton;
	[SerializeField] private Image m_PrevModelArrowImage;
	[SerializeField] private Image m_NextModelArrowImage;
	[SerializeField] private Image m_SelectedModelTypeImage;
	[SerializeField] private TMP_Text m_GuideLabelText;

	[Header("チーム別UIスプライト設定")]
	[SerializeField] private TeamThemeSprites m_RedTeamTheme;
	[SerializeField] private TeamThemeSprites m_BlueTeamTheme;

	[Header("誘導・操作アニメーション設定(DOTween)")]
	[Tooltip("未Ready時に左右矢印を軽く揺らす距離(px、0以下時は6px)")]
	[SerializeField] private float m_ArrowIdleNudgeDistance;
	[Tooltip("未Ready時の矢印往復の片道時間(秒、0以下時は0.7秒)")]
	[SerializeField] private float m_ArrowIdleNudgeDuration;
	[Tooltip("モデル変更時にタイプ画像を弾ませるスケール量(0以下時は0.14)")]
	[SerializeField] private float m_TypePunchScale;
	[Tooltip("モデル変更時の弾み時間(秒、0以下時は0.22秒)")]
	[SerializeField] private float m_TypePunchDuration;

	[Header("ローカルプレイヤー追従設定")]
	[Tooltip("有効時、モデル選択バーをローカルプレイヤーの台座位置へ追従配置します")]
	[SerializeField] private bool m_FollowLocalPlayer;
	[Tooltip("追従移動させるUIルート(ModelPickerBarのRectTransform)")]
	[SerializeField] private RectTransform m_FollowTargetRoot;
	[Tooltip("Canvas座標系での追従オフセット(X: 左右オフセット, Y: 上下オフセット)")]
	[SerializeField] private Vector2 m_FollowCanvasOffset;
	[Tooltip("Canvas枠外への見切れを防止するための左右余白パディング")]
	[SerializeField] private float m_CanvasMarginX;

	[Header("選択肢リスト")]
	[SerializeField] private ModelOptionItem[] m_ModelOptions;

	private bool m_CanCustomize;
	private bool m_IsInitialized;
	private bool m_HasCachedArrowBasePos;
	private Vector2 m_PrevArrowBasePos;
	private Vector2 m_NextArrowBasePos;
	private LobbyPlayerData m_CurrentLocalPlayer;
	private RectTransform m_CachedCanvasRect;
	private Camera m_CachedUiCamera;
	private Camera m_CachedMainCamera;
	private Tween m_PrevArrowTween;
	private Tween m_NextArrowTween;
	private Tween m_TypePunchTween;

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
		CacheArrowBasePositions();
		SetupListeners();
		SetupOptionVisuals();
	}

	private void Awake()
	{
		Initialize(m_LobbyManager);
	}

	private void OnDisable()
	{
		StopArrowIdleAnimation();
		KillTypePunchTween();
	}

	private void OnDestroy()
	{
		StopArrowIdleAnimation();
		KillTypePunchTween();
	}

	private void LateUpdate()
	{
		if (m_FollowLocalPlayer)
		{
			UpdateFollowUIPosition(m_CurrentLocalPlayer);
		}
	}

	/// <summary>
	/// ローカルプレイヤーの最新状態に合わせてボタンの有効状態、テーマ画像、誘導演出を更新します。
	/// </summary>
	public void RefreshState(LobbyPlayerData localPlayer, bool canCustomize)
	{
		m_CurrentLocalPlayer = localPlayer;
		m_CanCustomize = canCustomize;

		bool showPicker = localPlayer.Team == ETeamType.Red || localPlayer.Team == ETeamType.Blue;
		if (m_ModelPickerRoot != null && m_ModelPickerRoot.activeSelf != showPicker)
		{
			m_ModelPickerRoot.SetActive(showPicker);
		}

		if (m_PrevModelButton != null)
		{
			m_PrevModelButton.interactable = canCustomize;
		}

		if (m_NextModelButton != null)
		{
			m_NextModelButton.interactable = canCustomize;
		}

		ApplyTeamThemeSprites(localPlayer.Team);
		UpdateModelDisplayState(localPlayer.CharacterType);

		if (showPicker && canCustomize)
		{
			StartArrowIdleAnimation();
		}
		else
		{
			StopArrowIdleAnimation();
		}

		if (m_FollowLocalPlayer && showPicker)
		{
			UpdateFollowUIPosition(localPlayer);
		}
	}

	/// <summary>
	/// ローカルプレイヤーが立っている台座のワールド座標からScreen座標・Canvasローカル座標へ変換し、UIのX座標を追従配置します。
	/// </summary>
	public void UpdateFollowUIPosition(LobbyPlayerData localPlayer)
	{
		if (m_FollowTargetRoot == null ||
			(localPlayer.Team != ETeamType.Red && localPlayer.Team != ETeamType.Blue))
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
			float newY = m_FollowCanvasOffset.y != 0f
				? targetPos.y + m_FollowCanvasOffset.y
				: m_FollowTargetRoot.anchoredPosition.y;

			float marginX = m_CanvasMarginX > 0f ? m_CanvasMarginX : m_DefaultCanvasMarginX;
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

	private void CacheArrowBasePositions()
	{
		if (m_HasCachedArrowBasePos)
		{
			return;
		}

		if (m_PrevModelArrowImage != null)
		{
			m_PrevArrowBasePos = m_PrevModelArrowImage.rectTransform.anchoredPosition;
		}

		if (m_NextModelArrowImage != null)
		{
			m_NextArrowBasePos = m_NextModelArrowImage.rectTransform.anchoredPosition;
		}

		m_HasCachedArrowBasePos = true;
	}

	private void SetupListeners()
	{
		if (m_PrevModelButton != null)
		{
			m_PrevModelButton.onClick.AddListener(() => CycleModelOption(-1));
		}

		if (m_NextModelButton != null)
		{
			m_NextModelButton.onClick.AddListener(() => CycleModelOption(1));
		}
	}

	private void SetupOptionVisuals()
	{
		EnsureFocusGlow(m_PrevModelButton);
		EnsureFocusGlow(m_NextModelButton);

		if (m_SelectedModelTypeImage != null)
		{
			m_SelectedModelTypeImage.raycastTarget = false;
		}

		if (m_GuideLabelText != null)
		{
			m_GuideLabelText.raycastTarget = false;
		}
	}

	private static void EnsureFocusGlow(Selectable selectable)
	{
		if (selectable != null && !selectable.TryGetComponent<UIFocusGlowOutline>(out _))
		{
			selectable.gameObject.AddComponent<UIFocusGlowOutline>();
		}
	}

	private void CycleModelOption(int delta)
	{
		if (!m_CanCustomize || m_LobbyManager == null)
		{
			return;
		}

		ECharacterType nextType;
		if (m_ModelOptions == null || m_ModelOptions.Length == 0)
		{
			nextType = m_CurrentLocalPlayer.CharacterType == ECharacterType.Man
				? ECharacterType.Woman
				: ECharacterType.Man;
		}
		else
		{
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
			nextType = m_ModelOptions[nextIndex].CharacterType;
		}

		m_LobbyManager.SetCharacterType(nextType);
		PlayTypeChangeFeedback();
	}

	private void ApplyTeamThemeSprites(ETeamType team)
	{
		TeamThemeSprites theme = team == ETeamType.Red ? m_RedTeamTheme : m_BlueTeamTheme;
		if (theme.ModelArrowSprite == null)
		{
			return;
		}

		if (m_PrevModelArrowImage != null && m_PrevModelArrowImage.sprite != theme.ModelArrowSprite)
		{
			m_PrevModelArrowImage.sprite = theme.ModelArrowSprite;
		}

		if (m_NextModelArrowImage != null && m_NextModelArrowImage.sprite != theme.ModelArrowSprite)
		{
			m_NextModelArrowImage.sprite = theme.ModelArrowSprite;
		}
	}

	private void UpdateModelDisplayState(ECharacterType selectedType)
	{
		if (m_ModelOptions == null || m_SelectedModelTypeImage == null)
		{
			return;
		}

		for (int i = 0; i < m_ModelOptions.Length; i++)
		{
			if (m_ModelOptions[i].CharacterType == selectedType &&
				m_ModelOptions[i].TypeDisplaySprite != null)
			{
				if (m_SelectedModelTypeImage.sprite != m_ModelOptions[i].TypeDisplaySprite)
				{
					m_SelectedModelTypeImage.sprite = m_ModelOptions[i].TypeDisplaySprite;
				}
				break;
			}
		}
	}

	private void StartArrowIdleAnimation()
	{
		CacheArrowBasePositions();

		float distance = m_ArrowIdleNudgeDistance > 0.01f
			? m_ArrowIdleNudgeDistance
			: m_DefaultArrowNudgeDistance;
		float duration = m_ArrowIdleNudgeDuration > 0.01f
			? m_ArrowIdleNudgeDuration
			: m_DefaultArrowNudgeDuration;

		if (m_PrevModelArrowImage != null && m_PrevArrowTween == null)
		{
			RectTransform prevRect = m_PrevModelArrowImage.rectTransform;
			prevRect.anchoredPosition = m_PrevArrowBasePos;
			m_PrevArrowTween = prevRect
				.DOAnchorPosX(m_PrevArrowBasePos.x - distance, duration)
				.SetEase(Ease.InOutSine)
				.SetLoops(-1, LoopType.Yoyo)
				.SetUpdate(true);
		}

		if (m_NextModelArrowImage != null && m_NextArrowTween == null)
		{
			RectTransform nextRect = m_NextModelArrowImage.rectTransform;
			nextRect.anchoredPosition = m_NextArrowBasePos;
			m_NextArrowTween = nextRect
				.DOAnchorPosX(m_NextArrowBasePos.x + distance, duration)
				.SetEase(Ease.InOutSine)
				.SetLoops(-1, LoopType.Yoyo)
				.SetUpdate(true);
		}
	}

	private void StopArrowIdleAnimation()
	{
		if (m_PrevArrowTween != null)
		{
			m_PrevArrowTween.Kill();
			m_PrevArrowTween = null;
		}

		if (m_NextArrowTween != null)
		{
			m_NextArrowTween.Kill();
			m_NextArrowTween = null;
		}

		if (m_HasCachedArrowBasePos)
		{
			if (m_PrevModelArrowImage != null)
			{
				m_PrevModelArrowImage.rectTransform.anchoredPosition = m_PrevArrowBasePos;
			}

			if (m_NextModelArrowImage != null)
			{
				m_NextModelArrowImage.rectTransform.anchoredPosition = m_NextArrowBasePos;
			}
		}
	}

	private void PlayTypeChangeFeedback()
	{
		if (m_SelectedModelTypeImage == null)
		{
			return;
		}

		KillTypePunchTween();
		m_SelectedModelTypeImage.transform.localScale = Vector3.one;

		float punchScale = m_TypePunchScale > 0.001f ? m_TypePunchScale : m_DefaultTypePunchScale;
		float punchDuration = m_TypePunchDuration > 0.01f ? m_TypePunchDuration : m_DefaultTypePunchDuration;

		m_TypePunchTween = m_SelectedModelTypeImage.transform
			.DOPunchScale(Vector3.one * punchScale, punchDuration, 1, 0.5f)
			.SetUpdate(true);
	}

	private void KillTypePunchTween()
	{
		if (m_TypePunchTween != null)
		{
			m_TypePunchTween.Kill();
			m_TypePunchTween = null;
		}

		if (m_SelectedModelTypeImage != null)
		{
			m_SelectedModelTypeImage.transform.localScale = Vector3.one;
		}
	}
}
