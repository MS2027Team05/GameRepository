using TMPro;
using UnityEngine;

/// <summary>
/// PlayerResourceControllerから通知された残量を、uGUIゲージと数値表示に反映します。
/// プレイヤーPrefab内の子Canvasに配置し、Owner本人のHUDだけを表示します。
/// </summary>
public class PlayerResourceGaugeUI : MonoBehaviour
{
	[Header("ゲージ表示用Image (Image Type: Filled)")]
	[Tooltip("リソース残量を表示するImageです。Image TypeをFilledに設定してください。")]
	[SerializeField] private UnityEngine.UI.Image m_FillImage;

	[Header("現在値 / 最大値の表示用TextMeshPro")]
	[Tooltip("現在値と最大値を表示するTextMeshProUGUIです。")]
	[SerializeField] private TextMeshProUGUI m_ResourceText;

	private float m_LastDisplayedCurrent = -1.0f;
	private float m_LastDisplayedMaximum = -1.0f;

	/// <summary>
	/// リソース残量をゲージと数値表示に反映します。
	/// </summary>
	/// <param name="current">現在のリソース量</param>
	/// <param name="maximum">最大リソース量</param>
	public void SetResource(float current, float maximum)
	{
		float safeMaximum = Mathf.Max(0.0f, maximum);
		float safeCurrent = Mathf.Clamp(current, 0.0f, safeMaximum);

		if (Mathf.Abs(safeCurrent - m_LastDisplayedCurrent) < 0.0001f &&
			Mathf.Abs(safeMaximum - m_LastDisplayedMaximum) < 0.0001f)
		{
			return;
		}

		m_LastDisplayedCurrent = safeCurrent;
		m_LastDisplayedMaximum = safeMaximum;

		if (m_FillImage != null)
		{
			m_FillImage.fillAmount = safeMaximum > 0.0f
				? safeCurrent / safeMaximum
				: 0.0f;
		}

		if (m_ResourceText != null)
		{
			// TMPの数値書式を利用し、文字列連結による毎回の割り当てを避けます。
			m_ResourceText.SetText("{0:0.0} / {1:0.0}", safeCurrent, safeMaximum);
		}
	}
}
