using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// ゲームパッド選択(Select)およびマウスホバー(PointerEnter)を検知し、
/// ボタン外周に単色発光感のある枠線を表示する汎用UIフォーカスコンポーネント。
/// 任意のSelectable(Button、Toggle等)にアタッチして利用できます。
/// Image対象時は元スプライトの色に引っ張られない単色発光シェーダー描画を自動利用します。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Selectable))]
public sealed class UIFocusGlowOutline : MonoBehaviour,
	ISelectHandler,
	IDeselectHandler,
	IPointerEnterHandler,
	IPointerExitHandler
{
	private const string m_SolidGlowMaterialResourcePath = "UI/UISolidGlowOutline";
	private const string m_GlowChildObjectName = "__FocusGlowOutline";

	private static Material s_SharedGlowMaterial;

	[Header("発光枠線カラー設定")]
	[Tooltip("フォーカス時の基本枠線カラー(鮮やかな黄色)")]
	[SerializeField] private Color m_GlowColor = new Color(1.0f, 0.90f, 0.05f, 1.0f);

	[Tooltip("非フォーカス時の枠線カラー(通常は非表示のため透明)")]
	[SerializeField] private Color m_IdleColor = Color.clear;

	[Header("枠線サイズ・演出設定")]
	[Tooltip("枠線の太さ(ピクセル単位)")]
	[SerializeField] private Vector2 m_OutlineDistance = new Vector2(3.5f, -3.5f);

	[Tooltip("フォーカス中に微小な呼吸パルス(明滅・発光感)を付与するか")]
	[SerializeField] private bool m_EnablePulse = true;

	[Tooltip("パルスの速さ")]
	[SerializeField] private float m_PulseSpeed = 5.0f;

	[Tooltip("パルスによるアルファ・明度の揺らぎ幅(0〜0.4)")]
	[Range(0f, 0.4f)]
	[SerializeField] private float m_PulseIntensity = 0.18f;

	[Header("枠線付与先設定(任意)")]
	[Tooltip("枠線を表示するGraphicを明示指定します(未設定時は自身→targetGraphic→子Graphicの順で自動選択)")]
	[SerializeField] private Graphic m_TargetGraphicOverride;

	private Outline m_FallbackOutlineComponent;
	private Image m_TargetImage;
	private Image m_GlowOverlayImage;
	private UIFocusGlowOutlineMeshEffect m_GlowMeshEffect;
	private Selectable m_Selectable;
	private bool m_IsSelected;
	private bool m_IsPointerHovered;
	private bool m_IsDirtyVerticesRegistered;

	/// <summary>現在フォーカス(Pad選択またはマウスホバー)中であるか</summary>
	public bool IsFocused => m_IsSelected || m_IsPointerHovered;

	public Color GlowColor
	{
		get => m_GlowColor;
		set
		{
			m_GlowColor = value;
			UpdateVisualState();
		}
	}

	public Vector2 OutlineDistance
	{
		get => m_OutlineDistance;
		set
		{
			m_OutlineDistance = value;
			if (m_GlowMeshEffect != null)
			{
				m_GlowMeshEffect.SetOutlineDistance(value);
			}

			if (m_FallbackOutlineComponent != null)
			{
				m_FallbackOutlineComponent.effectDistance = value;
			}
		}
	}

	private void Awake()
	{
		m_Selectable = GetComponent<Selectable>();
		EnsureOutlineRenderer();
	}

	private void OnEnable()
	{
		EnsureOutlineRenderer();
		SyncOverlayImageProperties();
		UpdateVisualState();
	}

	private void OnDisable()
	{
		m_IsSelected = false;
		m_IsPointerHovered = false;
		UpdateVisualState();
	}

	private void OnDestroy()
	{
		UnregisterTargetImageCallback();
		if (m_GlowOverlayImage != null)
		{
			Destroy(m_GlowOverlayImage.gameObject);
			m_GlowOverlayImage = null;
			m_GlowMeshEffect = null;
		}
	}

	private void Update()
	{
		if (!m_EnablePulse || !IsFocused)
		{
			return;
		}

		if (m_Selectable != null && !m_Selectable.interactable)
		{
			return;
		}

		// unscaledTimeを用いてポーズ中でも一定周期で発光明滅
		float wave = (Mathf.Sin(Time.unscaledTime * m_PulseSpeed) + 1.0f) * 0.5f;
		float alphaFactor = 1.0f - (wave * m_PulseIntensity);

		Color activeColor = m_GlowColor;
		activeColor.a *= alphaFactor;

		if (m_GlowOverlayImage != null && m_GlowOverlayImage.enabled)
		{
			m_GlowOverlayImage.color = activeColor;
		}
		else if (m_FallbackOutlineComponent != null && m_FallbackOutlineComponent.enabled)
		{
			m_FallbackOutlineComponent.effectColor = activeColor;
		}
	}

	public void OnSelect(BaseEventData eventData)
	{
		m_IsSelected = true;
		UpdateVisualState();
	}

	public void OnDeselect(BaseEventData eventData)
	{
		m_IsSelected = false;
		UpdateVisualState();
	}

	public void OnPointerEnter(PointerEventData eventData)
	{
		m_IsPointerHovered = true;
		UpdateVisualState();
	}

	public void OnPointerExit(PointerEventData eventData)
	{
		m_IsPointerHovered = false;
		UpdateVisualState();
	}

	/// <summary>
	/// 外部から明示的にフォーカス状態を強制設定します(初期選択時など)。
	/// </summary>
	public void SetFocusState(bool focused)
	{
		m_IsSelected = focused;
		UpdateVisualState();
	}

	private void EnsureOutlineRenderer()
	{
		if (m_Selectable == null)
		{
			m_Selectable = GetComponent<Selectable>();
		}

		Graphic targetGraphic = ResolveOutlineTargetGraphic();
		if (targetGraphic == null)
		{
			return;
		}

		if (targetGraphic is Image targetImage)
		{
			Material glowMaterial = ResolveSharedGlowMaterial();
			if (glowMaterial != null)
			{
				EnsureSolidGlowOverlay(targetImage, glowMaterial);
				return;
			}
		}

		EnsureFallbackOutline(targetGraphic.gameObject);
	}

	private void EnsureSolidGlowOverlay(Image targetImage, Material glowMaterial)
	{
		if (m_TargetImage != targetImage)
		{
			UnregisterTargetImageCallback();
			m_TargetImage = targetImage;
		}

		if (!m_IsDirtyVerticesRegistered && m_TargetImage != null)
		{
			m_TargetImage.RegisterDirtyVerticesCallback(HandleTargetImageVerticesDirty);
			m_IsDirtyVerticesRegistered = true;
		}

		// 既存のUnity標準Outlineが付いていた場合は二重表示を防ぐため無効化
		if (targetImage.TryGetComponent<Outline>(out Outline legacyOutline))
		{
			legacyOutline.enabled = false;
		}

		if (m_GlowOverlayImage == null)
		{
			Transform existingChild = targetImage.transform.Find(m_GlowChildObjectName);
			GameObject overlayObj;
			if (existingChild != null)
			{
				overlayObj = existingChild.gameObject;
			}
			else
			{
				overlayObj = new GameObject(m_GlowChildObjectName, typeof(RectTransform));
				overlayObj.hideFlags = HideFlags.DontSave;
				overlayObj.transform.SetParent(targetImage.transform, false);
			}

			RectTransform rect = overlayObj.GetComponent<RectTransform>();
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = Vector2.zero;
			rect.offsetMax = Vector2.zero;
			rect.localRotation = Quaternion.identity;
			rect.localScale = Vector3.one;

			if (!overlayObj.TryGetComponent<LayoutElement>(out LayoutElement layoutElement))
			{
				layoutElement = overlayObj.AddComponent<LayoutElement>();
			}
			layoutElement.ignoreLayout = true;

			if (!overlayObj.TryGetComponent<Image>(out m_GlowOverlayImage))
			{
				m_GlowOverlayImage = overlayObj.AddComponent<Image>();
			}
			m_GlowOverlayImage.raycastTarget = false;
			m_GlowOverlayImage.material = glowMaterial;

			if (!overlayObj.TryGetComponent<UIFocusGlowOutlineMeshEffect>(out m_GlowMeshEffect))
			{
				m_GlowMeshEffect = overlayObj.AddComponent<UIFocusGlowOutlineMeshEffect>();
			}
		}

		if (m_GlowMeshEffect != null)
		{
			m_GlowMeshEffect.SetOutlineDistance(m_OutlineDistance);
		}
	}

	private void EnsureFallbackOutline(GameObject targetObject)
	{
		if (m_FallbackOutlineComponent == null)
		{
			m_FallbackOutlineComponent = targetObject.GetComponent<Outline>();
			if (m_FallbackOutlineComponent == null)
			{
				m_FallbackOutlineComponent = targetObject.AddComponent<Outline>();
			}
		}

		if (m_FallbackOutlineComponent != null)
		{
			m_FallbackOutlineComponent.effectDistance = m_OutlineDistance;
			m_FallbackOutlineComponent.useGraphicAlpha = true;
		}
	}

	private void HandleTargetImageVerticesDirty()
	{
		SyncOverlayImageProperties();
	}

	private void SyncOverlayImageProperties()
	{
		if (m_TargetImage == null || m_GlowOverlayImage == null)
		{
			return;
		}

		if (m_GlowOverlayImage.sprite != m_TargetImage.sprite)
		{
			m_GlowOverlayImage.sprite = m_TargetImage.sprite;
		}

		Sprite targetOverride = m_TargetImage.overrideSprite != m_TargetImage.sprite
			? m_TargetImage.overrideSprite
			: null;
		if (m_GlowOverlayImage.overrideSprite != targetOverride)
		{
			m_GlowOverlayImage.overrideSprite = targetOverride;
		}

		if (m_GlowOverlayImage.type != m_TargetImage.type)
		{
			m_GlowOverlayImage.type = m_TargetImage.type;
		}

		if (m_GlowOverlayImage.preserveAspect != m_TargetImage.preserveAspect)
		{
			m_GlowOverlayImage.preserveAspect = m_TargetImage.preserveAspect;
		}

		if (m_GlowOverlayImage.fillCenter != m_TargetImage.fillCenter)
		{
			m_GlowOverlayImage.fillCenter = m_TargetImage.fillCenter;
		}

		if (m_GlowOverlayImage.fillMethod != m_TargetImage.fillMethod)
		{
			m_GlowOverlayImage.fillMethod = m_TargetImage.fillMethod;
		}

		if (m_GlowOverlayImage.fillOrigin != m_TargetImage.fillOrigin)
		{
			m_GlowOverlayImage.fillOrigin = m_TargetImage.fillOrigin;
		}

		if (!Mathf.Approximately(m_GlowOverlayImage.fillAmount, m_TargetImage.fillAmount))
		{
			m_GlowOverlayImage.fillAmount = m_TargetImage.fillAmount;
		}

		if (m_GlowOverlayImage.fillClockwise != m_TargetImage.fillClockwise)
		{
			m_GlowOverlayImage.fillClockwise = m_TargetImage.fillClockwise;
		}

		if (m_GlowOverlayImage.useSpriteMesh != m_TargetImage.useSpriteMesh)
		{
			m_GlowOverlayImage.useSpriteMesh = m_TargetImage.useSpriteMesh;
		}

		if (!Mathf.Approximately(m_GlowOverlayImage.pixelsPerUnitMultiplier, m_TargetImage.pixelsPerUnitMultiplier))
		{
			m_GlowOverlayImage.pixelsPerUnitMultiplier = m_TargetImage.pixelsPerUnitMultiplier;
		}

		if (m_GlowOverlayImage.maskable != m_TargetImage.maskable)
		{
			m_GlowOverlayImage.maskable = m_TargetImage.maskable;
		}

		if (m_GlowOverlayImage.raycastTarget)
		{
			m_GlowOverlayImage.raycastTarget = false;
		}
	}

	private Graphic ResolveOutlineTargetGraphic()
	{
		if (m_TargetGraphicOverride != null)
		{
			return m_TargetGraphicOverride;
		}

		Graphic selfGraphic = GetComponent<Graphic>();
		if (selfGraphic != null)
		{
			return selfGraphic;
		}

		if (m_Selectable != null && m_Selectable.targetGraphic != null)
		{
			return m_Selectable.targetGraphic;
		}

		return GetComponentInChildren<Graphic>(true);
	}

	private void UnregisterTargetImageCallback()
	{
		if (m_IsDirtyVerticesRegistered && m_TargetImage != null)
		{
			m_TargetImage.UnregisterDirtyVerticesCallback(HandleTargetImageVerticesDirty);
		}
		m_IsDirtyVerticesRegistered = false;
	}

	private static Material ResolveSharedGlowMaterial()
	{
		if (s_SharedGlowMaterial == null)
		{
			s_SharedGlowMaterial = Resources.Load<Material>(m_SolidGlowMaterialResourcePath);
		}
		return s_SharedGlowMaterial;
	}

	private void UpdateVisualState()
	{
		bool show = IsFocused && (m_Selectable == null || m_Selectable.interactable);

		if (m_GlowOverlayImage != null)
		{
			if (show)
			{
				SyncOverlayImageProperties();
			}

			m_GlowOverlayImage.enabled = show;
			m_GlowOverlayImage.color = show ? m_GlowColor : m_IdleColor;

			if (m_GlowMeshEffect != null)
			{
				m_GlowMeshEffect.SetOutlineDistance(m_OutlineDistance);
			}
			return;
		}

		if (m_FallbackOutlineComponent == null)
		{
			return;
		}

		m_FallbackOutlineComponent.enabled = show;
		m_FallbackOutlineComponent.effectColor = show ? m_GlowColor : m_IdleColor;
		m_FallbackOutlineComponent.effectDistance = m_OutlineDistance;
	}
}
