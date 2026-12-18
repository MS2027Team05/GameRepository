using DG.Tweening;
using TMPro;
using UnityEngine;

/// <summary>
/// 観戦画面上の字幕型実況パネルに対して、タイプライター風の文字起こし表示とフェードアウトを制御するUIコンポーネント。
/// </summary>
public sealed class SpectatorCommentaryUIController : MonoBehaviour
{
	private enum EDisplayPhase
	{
		Hidden,
		Typing,
		Holding,
		FadingOut
	}

	private const float m_DefaultCharactersPerSecond = 28.0f;
	private const float m_DefaultFadeInDuration = 0.18f;
	private const float m_DefaultFadeOutDuration = 0.4f;
	private const float m_DefaultDisplayDuration = 3.5f;

	[Header("字幕UI参照")]
	[SerializeField] private TMP_Text m_CommentaryText;
	[SerializeField] private CanvasGroup m_CanvasGroup;
	[SerializeField] private GameObject m_PanelRoot;

	[Header("文字起こし・フェード設定(0以下で既定値を使用)")]
	[Tooltip("1秒あたりに表示する文字数(0以下で既定値28文字/秒)")]
	[SerializeField] private float m_CharactersPerSecond;
	[Tooltip("字幕表示開始時のフェードイン時間(秒、0以下で既定値0.18秒)")]
	[SerializeField] private float m_FadeInDuration;
	[Tooltip("字幕表示終了時のフェードアウト時間(秒、0以下で既定値0.4秒)")]
	[SerializeField] private float m_FadeOutDuration;
	[Tooltip("文字起こし完了後に字幕を維持する標準秒数(秒、0以下で既定値3.5秒)")]
	[SerializeField] private float m_DefaultDisplayDurationSeconds;

	private EDisplayPhase m_Phase = EDisplayPhase.Hidden;
	private Tween m_FadeTween;
	private float m_TypingElapsed;
	private float m_HoldElapsed;
	private float m_ActiveHoldDuration;
	private int m_TotalVisibleCharacters;

	private void Awake()
	{
		if (m_CanvasGroup == null)
		{
			m_CanvasGroup = GetComponent<CanvasGroup>();
		}

		HideImmediate();
	}

	private void OnDisable()
	{
		m_FadeTween?.Kill();
		m_FadeTween = null;
	}

	private void OnDestroy()
	{
		m_FadeTween?.Kill();
		m_FadeTween = null;
	}

	/// <summary>
	/// 指定された実況テキストをタイプライター風に文字起こし表示します。
	/// </summary>
	public void ShowCommentary(string formattedText, float displayDuration)
	{
		if (m_CommentaryText == null)
		{
			return;
		}

		m_FadeTween?.Kill();
		m_FadeTween = null;

		if (m_PanelRoot != null && !m_PanelRoot.activeSelf)
		{
			m_PanelRoot.SetActive(true);
		}

		m_CommentaryText.text = formattedText ?? string.Empty;
		m_CommentaryText.maxVisibleCharacters = 0;
		m_CommentaryText.ForceMeshUpdate();

		m_TotalVisibleCharacters = m_CommentaryText.textInfo.characterCount;
		m_TypingElapsed = 0f;
		m_HoldElapsed = 0f;
		m_ActiveHoldDuration = displayDuration > 0.1f
			? displayDuration
			: (m_DefaultDisplayDurationSeconds > 0.1f ? m_DefaultDisplayDurationSeconds : m_DefaultDisplayDuration);
		m_Phase = m_TotalVisibleCharacters > 0 ? EDisplayPhase.Typing : EDisplayPhase.Holding;

		if (m_CanvasGroup != null)
		{
			float fadeIn = m_FadeInDuration > 0.01f ? m_FadeInDuration : m_DefaultFadeInDuration;
			m_FadeTween = m_CanvasGroup.DOFade(1f, fadeIn).SetUpdate(true);
		}
	}

	/// <summary>
	/// 字幕表示を即座に非表示へ戻します。
	/// </summary>
	public void HideImmediate()
	{
		m_FadeTween?.Kill();
		m_FadeTween = null;
		m_Phase = EDisplayPhase.Hidden;

		if (m_CanvasGroup != null)
		{
			m_CanvasGroup.alpha = 0f;
		}

		if (m_CommentaryText != null)
		{
			m_CommentaryText.text = string.Empty;
			m_CommentaryText.maxVisibleCharacters = 0;
		}

		if (m_PanelRoot != null && m_PanelRoot != gameObject)
		{
			m_PanelRoot.SetActive(false);
		}
	}

	private void Update()
	{
		switch (m_Phase)
		{
			case EDisplayPhase.Typing:
				UpdateTyping();
				break;
			case EDisplayPhase.Holding:
				UpdateHolding();
				break;
		}
	}

	private void UpdateTyping()
	{
		float cps = m_CharactersPerSecond > 0.1f ? m_CharactersPerSecond : m_DefaultCharactersPerSecond;
		m_TypingElapsed += Time.unscaledDeltaTime;

		int visibleCount = Mathf.FloorToInt(m_TypingElapsed * cps);
		if (visibleCount >= m_TotalVisibleCharacters)
		{
			m_CommentaryText.maxVisibleCharacters = m_TotalVisibleCharacters;
			m_Phase = EDisplayPhase.Holding;
			m_HoldElapsed = 0f;
			return;
		}

		m_CommentaryText.maxVisibleCharacters = visibleCount;
	}

	private void UpdateHolding()
	{
		m_HoldElapsed += Time.unscaledDeltaTime;
		if (m_HoldElapsed < m_ActiveHoldDuration)
		{
			return;
		}

		BeginFadeOut();
	}

	private void BeginFadeOut()
	{
		m_Phase = EDisplayPhase.FadingOut;
		if (m_CanvasGroup == null)
		{
			HideImmediate();
			return;
		}

		float fadeOut = m_FadeOutDuration > 0.01f ? m_FadeOutDuration : m_DefaultFadeOutDuration;
		m_FadeTween?.Kill();
		m_FadeTween = m_CanvasGroup.DOFade(0f, fadeOut)
			.SetUpdate(true)
			.OnComplete(HandleFadeOutCompleted);
	}

	private void HandleFadeOutCompleted()
	{
		m_FadeTween = null;
		if (m_Phase == EDisplayPhase.FadingOut)
		{
			HideImmediate();
		}
	}
}
