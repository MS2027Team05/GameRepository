
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;

/// <summary>
/// 共通エネルギー残量を左右2つのゲージに表示します。
/// 必要エネルギー未満になると、該当するゲージをオレンジ色にします。
/// </summary>
public class PlayerResourceGaugeUI : MonoBehaviour
{
	[Header("左ゲージ（移動アクション）")]
	[SerializeField] private RectTransform m_LeftNormalMask;
	[SerializeField] private RectTransform m_LeftOrangeMask;

	[Header("右ゲージ（ボール引き寄せ）")]
	[SerializeField] private RectTransform m_RightNormalMask;
	[SerializeField] private RectTransform m_RightOrangeMask;

	[Header("円弧ゲージ画像")]
	[SerializeField] private Image m_LeftNormalImage;
	[SerializeField] private Image m_LeftOrangeImage;
	[SerializeField] private Image m_RightNormalImage;
	[SerializeField] private Image m_RightOrangeImage;

	[Header("アクション必要エネルギー")]
	[SerializeField, Min(0f)] private float m_MoveRequiredCost = 35f;
	[SerializeField, Min(0f)] private float m_ElectricRequiredCost = 20f;

	[Header("ゲージアニメーション")]
	[SerializeField, Min(0f)] private float m_AnimationSpeed = 2f;

	[Header("数値表示（任意）")]
	[SerializeField] private bool m_EnableResourceText = true;
	[SerializeField] private TextMeshProUGUI m_ResourceText;

	private float m_LastDisplayedCurrent = -1.0f;
	private float m_LastDisplayedMaximum = -1.0f;

	private float m_CurrentResource;
	private float m_MaxResource;

	private float m_CurrentDisplayRatio;
	private float m_TargetDisplayRatio;

	// 円弧ゲージに渡すエネルギー割合
	private float m_CurrentEnergyRatio;

	private float m_LeftNormalFullHeight;
	private float m_LeftOrangeFullHeight;
	private float m_RightNormalFullHeight;
	private float m_RightOrangeFullHeight;

	private bool m_HasResource;
	private bool m_Initialized;

	private Material m_LeftNormalMaterial;
	private Material m_RightNormalMaterial;
	private Material m_LeftOrangeMaterial;
	private Material m_RightOrangeMaterial;

	private Sprite m_LeftNormalSprite;
	private Sprite m_LeftOrangeSprite;
	private Sprite m_RightNormalSprite;
	private Sprite m_RightOrangeSprite;

	private void Start()
	{
		// Canvasのレイアウトを確定してからMaskの高さを取得
		Canvas.ForceUpdateCanvases();

		if (!CheckReferences())
			return;

		m_LeftNormalFullHeight = m_LeftNormalMask.rect.height;
		m_LeftOrangeFullHeight = m_LeftOrangeMask.rect.height;
		m_RightNormalFullHeight = m_RightNormalMask.rect.height;
		m_RightOrangeFullHeight = m_RightOrangeMask.rect.height;

		// ゲージ画像ごとに専用マテリアルを生成
		m_LeftNormalMaterial = CreateMaterialInstance(m_LeftNormalImage);
		m_LeftOrangeMaterial = CreateMaterialInstance(m_LeftOrangeImage);
		m_RightNormalMaterial = CreateMaterialInstance(m_RightNormalImage);
		m_RightOrangeMaterial = CreateMaterialInstance(m_RightOrangeImage);

		// マテリアル生成に失敗した場合は終了
		if (m_LeftNormalMaterial == null ||
			m_LeftOrangeMaterial == null ||
			m_RightNormalMaterial == null ||
			m_RightOrangeMaterial == null)
		{
			enabled = false;
			return;
		}

		// 各ゲージの縦横比をマテリアルに設定
		SetAspectRatio(m_LeftNormalMaterial, m_LeftNormalImage);
		SetAspectRatio(m_LeftOrangeMaterial, m_LeftOrangeImage);
		SetAspectRatio(m_RightNormalMaterial, m_RightNormalImage);
		SetAspectRatio(m_RightOrangeMaterial, m_RightOrangeImage);

		m_LeftNormalSprite = m_LeftNormalImage.sprite;
		m_LeftOrangeSprite = m_LeftOrangeImage.sprite;
		m_RightNormalSprite = m_RightNormalImage.sprite;
		m_RightOrangeSprite = m_RightOrangeImage.sprite;

		m_Initialized = true;

		// 初回表示はアニメーションさせず、現在値に合わせる
		if (m_HasResource)
			m_CurrentDisplayRatio = m_TargetDisplayRatio;

		UpdateGauge();
	}

	private Material CreateMaterialInstance(Image image)
	{
		if (image == null || image.material == null)
		{
			Debug.LogError(
				"[PlayerResourceGaugeUI] ImageまたはMaterialが設定されていません。",
				this
			);
			return null;
		}

		Material material = new Material(image.material);
		image.material = material;

		return material;
	}

	private void SetAspectRatio(Material material, Image image)
	{
		if (material == null || image == null)
			return;

		Rect rect = image.rectTransform.rect;

		if (rect.height <= 0f)
			return;

		float aspectRatio = rect.width / rect.height;

		material.SetFloat("_AspectRatio", aspectRatio);
	}

	private void Update()
	{
		if (!m_Initialized || !m_HasResource)
			return;

		// エネルギーの増減を滑らかに表示
		m_CurrentDisplayRatio = Mathf.MoveTowards(
			m_CurrentDisplayRatio,
			m_TargetDisplayRatio,
			m_AnimationSpeed * Time.deltaTime
		);

		UpdateGauge();
	}

	/// <summary>
	/// PlayerResourceControllerからエネルギー残量を受け取ります。
	/// </summary>
	public void SetResource(float current, float maximum)
	{
		float safeMaximum = Mathf.Max(0f, maximum);
		float safeCurrent = Mathf.Clamp(current, 0f, safeMaximum);

		if (m_HasResource &&
			Mathf.Abs(safeCurrent - m_LastDisplayedCurrent) < 0.0001f &&
			Mathf.Abs(safeMaximum - m_LastDisplayedMaximum) < 0.0001f)
		{
			return;
		}

		m_MaxResource = safeMaximum;
		m_CurrentResource = safeCurrent;
		m_LastDisplayedCurrent = safeCurrent;
		m_LastDisplayedMaximum = safeMaximum;

		// 現在のエネルギー割合を計算
		m_CurrentEnergyRatio = m_MaxResource > 0f
			? Mathf.Clamp01(m_CurrentResource / m_MaxResource)
			: 0f;

		m_TargetDisplayRatio = m_CurrentEnergyRatio;

		// 初回だけは即座に現在値へ合わせる
		if (!m_HasResource)
		{
			m_CurrentDisplayRatio = m_TargetDisplayRatio;
			m_HasResource = true;
		}

		if (m_ResourceText != null && m_EnableResourceText == true)
		{
			m_ResourceText.SetText(
				"{0:F2} / {1:F2}",
				m_CurrentResource,
				m_MaxResource
			);
		}

		if (m_Initialized)
			UpdateGauge();
	}

	private void UpdateGauge()
	{
		if (!m_Initialized)
			return;

		// 実際のエネルギー残量を基準に色を切り替える
		bool leftInsufficient =
			m_CurrentResource < m_MoveRequiredCost;

		bool rightInsufficient =
			m_CurrentResource < m_ElectricRequiredCost;

		// 左右の通常画像を常時表示
		SetMaskVisible(m_LeftNormalMask, true);
		SetMaskVisible(m_RightNormalMask, true);

		// オレンジ側のGameObjectは使用しない
		SetMaskVisible(m_LeftOrangeMask, false);
		SetMaskVisible(m_RightOrangeMask, false);

		// 1つのImage内でSpriteを切り替える
		m_LeftNormalImage.sprite =
			leftInsufficient ? m_LeftOrangeSprite : m_LeftNormalSprite;

		m_RightNormalImage.sprite =
			rightInsufficient ? m_RightOrangeSprite : m_RightNormalSprite;

		UpdateArcGauge();
	}

	private void UpdateArcGauge()
	{
		if (!m_Initialized) return;

		float fill = Mathf.Clamp01(m_CurrentDisplayRatio);

		if (m_LeftNormalMaterial != null)
			m_LeftNormalMaterial.SetFloat("_Fill", fill);

		if (m_RightNormalMaterial != null)
			m_RightNormalMaterial.SetFloat("_Fill", fill);

		if (m_LeftOrangeMaterial != null)
			m_LeftOrangeMaterial.SetFloat("_Fill", fill);

		if (m_RightOrangeMaterial != null)
			m_RightOrangeMaterial.SetFloat("_Fill", fill);
	}

	private void SetMaskVisible(RectTransform mask, bool visible)
	{
		if (mask != null && mask.gameObject.activeSelf != visible)
			mask.gameObject.SetActive(visible);
	}

	private bool CheckReferences()
	{
		if (m_LeftNormalImage == null ||
			m_LeftOrangeImage == null ||
			m_RightNormalImage == null ||
			m_RightOrangeImage == null)
		{
			Debug.LogError(
				"[PlayerResourceGaugeUI] ゲージ画像の参照が設定されていません。",
				this
			);

			enabled = false;
			return false;
		}

		return true;
	}
}
