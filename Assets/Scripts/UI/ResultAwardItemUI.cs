
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// リザルト画面でローカルプレイヤーの個人表彰(実績)1項目分を表示するUIコンポーネント。
/// 金/銀のメダル画像、文言テキスト、および個別背景画像の表示を制御します。
/// </summary>
public class ResultAwardItemUI : MonoBehaviour
{
	[Header("UI要素参照")]
	[Tooltip("1実績ごとの背景Image(任意)")]
	[SerializeField] private Image m_BackgroundImage;

	[Tooltip("金/銀メダルを表示するImage")]
	[SerializeField] private Image m_MedalImage;

	[Tooltip("称号名と記録値を表示するTextMeshProUGUI(任意)")]
	[SerializeField] private TextMeshProUGUI m_AwardText;

	[Header("ランク別メダル画像設定")]
	[Tooltip("1位(金)用のメダルSprite")]
	[SerializeField] private Sprite m_GoldMedalSprite;

	[Tooltip("2位(銀)用のメダルSprite")]
	[SerializeField] private Sprite m_SilverMedalSprite;

	[Header("ランク別背景画像設定")]
	[Tooltip("1位(金)用の背景Sprite")]
	[SerializeField] private Sprite m_GoldBackgroundSprite;

	[Tooltip("2位(銀)用の背景Sprite")]
	[SerializeField] private Sprite m_SilverBackgroundSprite;

	[Header("ランク別カラー設定")]
	[Tooltip("1位(金)用のメダル乗算カラー")]
	[SerializeField] private Color m_GoldMedalColor = Color.white;

	[Tooltip("2位(銀)用のメダル乗算カラー")]
	[SerializeField] private Color m_SilverMedalColor = Color.white;

	[Tooltip("1位(金)用の個別背景カラー(アルファ値が0より大きい場合のみ適用)")]
	[SerializeField] private Color m_GoldBackgroundColor = Color.white;

	[Tooltip("2位(銀)用の個別背景カラー(アルファ値が0より大きい場合のみ適用)")]
	[SerializeField] private Color m_SilverBackgroundColor = Color.white;

	/// <summary>
	/// 指定された実績データをもとにUIの表示を更新し、項目を有効化します。
	/// </summary>
	public void SetAward(in PlayerAwardEntry award)
	{
		gameObject.SetActive(true);

		bool isGold = award.m_Rank <= 1;

		ApplyMedalVisual(isGold);
		ApplyBackgroundVisual(isGold);

		if (m_AwardText != null)
		{
			m_AwardText.text =
				MatchAwardEvaluator.FormatAwardUiText(award);
		}
	}

	/// <summary>
	/// この実績項目スロットを非表示にします。
	/// </summary>
	public void Hide()
	{
		gameObject.SetActive(false);
	}

	/// <summary>
	/// ランクに応じてメダル画像とカラーを設定します。
	/// </summary>
	private void ApplyMedalVisual(bool isGold)
	{
		if (m_MedalImage == null)
		{
			return;
		}

		Sprite targetSprite =
			isGold ? m_GoldMedalSprite : m_SilverMedalSprite;

		if (targetSprite != null)
		{
			m_MedalImage.sprite = targetSprite;
		}

		Color targetColor =
			isGold ? m_GoldMedalColor : m_SilverMedalColor;

		if (targetColor.a > 0.0f)
		{
			m_MedalImage.color = targetColor;
		}
	}

	/// <summary>
	/// ランクに応じて背景画像とカラーを設定します。
	/// </summary>
	private void ApplyBackgroundVisual(bool isGold)
	{
		if (m_BackgroundImage == null)
		{
			return;
		}

		Sprite targetSprite =
			isGold ? m_GoldBackgroundSprite : m_SilverBackgroundSprite;

		if (targetSprite != null)
		{
			m_BackgroundImage.sprite = targetSprite;
		}

		Color targetColor =
			isGold ? m_GoldBackgroundColor : m_SilverBackgroundColor;

		if (targetColor.a > 0.0f)
		{
			m_BackgroundImage.color = targetColor;
		}
	}
}
