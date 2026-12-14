using DG.Tweening;
using UnityEngine;

/// <summary>
/// MatchManagerが同期する残り時間とチーム得点をHUDへ表示します。
/// </summary>
public class MatchHudController : MonoBehaviour
{
	private const string m_DefaultGoalBannerMessage = "GOAL!!!";
	private const float m_DefaultGoalSlideDuration = 0.45f;
	private const float m_DefaultGoalSlideStartOffsetX = 1200.0f;
	private const float m_GoalSlideOffscreenMargin = 100.0f;
	private static readonly Color m_DefaultRedGoalColor = new Color(1.0f, 0.33333334f, 0.33333334f, 1.0f);
	private static readonly Color m_DefaultBlueGoalColor = new Color(0.33333334f, 0.53333334f, 1.0f, 1.0f);

	[SerializeField] private MatchManager m_MatchManager;
	[SerializeField] private TMPro.TMP_Text m_RemainingTimeText;
	[SerializeField] private TMPro.TMP_Text m_RedScoreText;
	[SerializeField] private TMPro.TMP_Text m_BlueScoreText;
	[SerializeField] private TMPro.TMP_Text m_CountdownText;
	[Header("得点演出中の文字")]
	[Tooltip("文字と背景板をまとめてスライド・表示切替する場合の親RectTransform(任意)。")]
	[SerializeField] private RectTransform m_GoalBannerRoot;
	[SerializeField] private TMPro.TMP_Text m_GoalMessageText;
	[Tooltip("得点時に表示する文言を設定します(未設定時はGOAL!!!)。")]
	[SerializeField] private string m_GoalBannerMessage;
	[Tooltip("Redチーム得点時のテキスト色を設定します(未設定時は既定の赤)。")]
	[SerializeField] private Color m_RedGoalColor;
	[Tooltip("Blueチーム得点時のテキスト色を設定します(未設定時は既定の青)。")]
	[SerializeField] private Color m_BlueGoalColor;
	[Tooltip("右端から中央へ移動する秒数です(0以下で既定値0.45秒)。")]
	[SerializeField] private float m_GoalSlideDuration;
	[Tooltip("中央位置から右外側への開始Xオフセットです(0以下で親Rect幅から自動算出)。")]
	[SerializeField] private float m_GoalSlideStartOffsetX;
	[Header("リプレイ演出中の文字(任意)")]
	[Tooltip("リプレイ表記の文字と背景板をまとめて表示切替する場合の親オブジェクト(任意)。")]
	[SerializeField] private GameObject m_ReplayBannerRoot;
	[SerializeField] private TMPro.TMP_Text m_ReplayMessageText;
	[SerializeField] private string m_ReplayMessage;
	private string m_LastGoalMessage;
	private int m_LastCountdownSeconds = -1;
	private bool m_HasShownReplayMessage;
	private Tween m_GoalSlideTween;
	private Vector2 m_GoalMessageBaseAnchoredPos;
	private bool m_HasGoalMessageBasePos;
	private bool m_WasGoalBannerVisible;
	private ETeamType m_LastGoalScoringTeam = ETeamType.None;

	private void Awake()
	{
		EnsureGoalMessageBasePos();
	}

	private void OnEnable()
	{
		if (m_MatchManager == null)
		{
			Debug.LogError("[MatchHudController] MatchManagerが設定されていません。");
			return;
		}

		m_MatchManager.RemainingTimeChanged += UpdateRemainingTime;
		m_MatchManager.InfiniteTimeEnabledChanged += HandleInfiniteTimeEnabledChanged;
		m_MatchManager.RedScoreChanged += UpdateRedScore;
		m_MatchManager.BlueScoreChanged += UpdateBlueScore;

		UpdateRemainingTime(m_MatchManager.RemainingTimeSeconds);
		UpdateRedScore(m_MatchManager.RedScore);
		UpdateBlueScore(m_MatchManager.BlueScore);
		UpdateCountdown();
		UpdateGoalMessage();
		UpdateReplayMessage();
	}

	private void OnDisable()
	{
		HideGoalBanner();
		if (m_ReplayBannerRoot != null) m_ReplayBannerRoot.SetActive(false);
		if (m_ReplayMessageText != null) m_ReplayMessageText.enabled = false;
		m_HasShownReplayMessage = false;
		if (m_MatchManager == null)
		{
			return;
		}

		m_MatchManager.RemainingTimeChanged -= UpdateRemainingTime;
		m_MatchManager.InfiniteTimeEnabledChanged -= HandleInfiniteTimeEnabledChanged;
		m_MatchManager.RedScoreChanged -= UpdateRedScore;
		m_MatchManager.BlueScoreChanged -= UpdateBlueScore;
	}

	private void OnDestroy()
	{
		HideGoalBanner();
	}

	private void HandleInfiniteTimeEnabledChanged(bool isInfiniteTime)
	{
		if (m_MatchManager != null)
		{
			UpdateRemainingTime(m_MatchManager.RemainingTimeSeconds);
		}
	}

	private void UpdateRemainingTime(int remainingTimeSeconds)
	{
		if (m_RemainingTimeText == null)
		{
			return;
		}

		if (m_MatchManager != null && m_MatchManager.IsInfiniteTimeEnabled)
		{
			m_RemainingTimeText.SetText("--:--");
			return;
		}

		int minutes = remainingTimeSeconds / 60;
		int seconds = remainingTimeSeconds % 60;
		m_RemainingTimeText.SetText("{0:00}:{1:00}", minutes, seconds);
	}

	private void Update()
	{
		UpdateCountdown();
		UpdateGoalMessage();
		UpdateReplayMessage();
	}

	private void UpdateReplayMessage()
	{
		if (m_ReplayMessageText == null && m_ReplayBannerRoot == null) return;
		bool visible = m_MatchManager != null && m_MatchManager.IsSpawned &&
			m_MatchManager.MatchState == MatchManager.EMatchState.GoalReplay;

		if (m_ReplayBannerRoot != null && m_ReplayBannerRoot.activeSelf != visible)
		{
			m_ReplayBannerRoot.SetActive(visible);
		}

		if (m_ReplayMessageText != null && m_ReplayMessageText.enabled != visible)
		{
			m_ReplayMessageText.enabled = visible;
		}

		if (!visible)
		{
			m_HasShownReplayMessage = false;
			return;
		}

		if (m_ReplayMessageText != null && !m_HasShownReplayMessage && !string.IsNullOrWhiteSpace(m_ReplayMessage))
		{
			m_HasShownReplayMessage = true;
			m_ReplayMessageText.SetText(m_ReplayMessage);
		}
	}

	private void UpdateGoalMessage()
	{
		if (m_GoalMessageText == null) return;
		bool visible = m_MatchManager != null && m_MatchManager.IsSpawned &&
			m_MatchManager.MatchState == MatchManager.EMatchState.GoalCelebration;
		if (!visible)
		{
			HideGoalBanner();
			return;
		}

		ETeamType scoringTeam = m_MatchManager.GoalScoringTeam;
		if (scoringTeam != ETeamType.Red && scoringTeam != ETeamType.Blue)
		{
			HideGoalBanner();
			return;
		}

		string message = !string.IsNullOrWhiteSpace(m_GoalBannerMessage)
			? m_GoalBannerMessage
			: m_DefaultGoalBannerMessage;

		if (message != m_LastGoalMessage)
		{
			m_LastGoalMessage = message;
			m_GoalMessageText.SetText(message);
		}

		if (m_LastGoalScoringTeam != scoringTeam)
		{
			m_LastGoalScoringTeam = scoringTeam;
			m_GoalMessageText.color = ResolveGoalBannerColor(scoringTeam);
		}

		if (!m_WasGoalBannerVisible)
		{
			StartGoalBannerSlide();
		}
	}

	private void EnsureGoalMessageBasePos()
	{
		if (m_HasGoalMessageBasePos)
		{
			return;
		}

		RectTransform target = ResolveGoalSlideTarget();
		if (target == null)
		{
			return;
		}

		m_GoalMessageBaseAnchoredPos = target.anchoredPosition;
		m_HasGoalMessageBasePos = true;
	}

	private RectTransform ResolveGoalSlideTarget()
	{
		if (m_GoalBannerRoot != null)
		{
			return m_GoalBannerRoot;
		}

		return m_GoalMessageText != null ? m_GoalMessageText.rectTransform : null;
	}

	private void StartGoalBannerSlide()
	{
		RectTransform rectTransform = ResolveGoalSlideTarget();
		if (rectTransform == null)
		{
			return;
		}

		EnsureGoalMessageBasePos();
		m_WasGoalBannerVisible = true;
		if (m_GoalBannerRoot != null && !m_GoalBannerRoot.gameObject.activeSelf)
		{
			m_GoalBannerRoot.gameObject.SetActive(true);
		}
		if (m_GoalMessageText != null)
		{
			m_GoalMessageText.enabled = true;
		}

		m_GoalSlideTween?.Kill();
		m_GoalSlideTween = null;

		float startOffsetX = ResolveGoalSlideStartOffsetX(rectTransform);
		float duration = m_GoalSlideDuration > 0.01f ? m_GoalSlideDuration : m_DefaultGoalSlideDuration;

		rectTransform.anchoredPosition = new Vector2(
			m_GoalMessageBaseAnchoredPos.x + startOffsetX,
			m_GoalMessageBaseAnchoredPos.y);

		m_GoalSlideTween = rectTransform
			.DOAnchorPosX(m_GoalMessageBaseAnchoredPos.x, duration)
			.SetEase(Ease.OutSine)
			.SetUpdate(true);
	}

	private void HideGoalBanner()
	{
		m_GoalSlideTween?.Kill();
		m_GoalSlideTween = null;
		m_WasGoalBannerVisible = false;
		m_LastGoalScoringTeam = ETeamType.None;

		RectTransform slideTarget = ResolveGoalSlideTarget();
		if (slideTarget != null && m_HasGoalMessageBasePos)
		{
			slideTarget.anchoredPosition = m_GoalMessageBaseAnchoredPos;
		}

		if (m_GoalBannerRoot != null && m_GoalBannerRoot.gameObject.activeSelf)
		{
			m_GoalBannerRoot.gameObject.SetActive(false);
		}

		if (m_GoalMessageText != null)
		{
			m_GoalMessageText.enabled = false;
		}
	}

	private float ResolveGoalSlideStartOffsetX(RectTransform rectTransform)
	{
		if (m_GoalSlideStartOffsetX > 0.0f)
		{
			return m_GoalSlideStartOffsetX;
		}

		if (rectTransform.parent is RectTransform parentRect && parentRect.rect.width > 1.0f)
		{
			return (parentRect.rect.width * 0.5f) + (rectTransform.rect.width * 0.5f) + m_GoalSlideOffscreenMargin;
		}

		return m_DefaultGoalSlideStartOffsetX;
	}

	private Color ResolveGoalBannerColor(ETeamType scoringTeam)
	{
		if (scoringTeam == ETeamType.Red)
		{
			return m_RedGoalColor.a > 0.0f ? m_RedGoalColor : m_DefaultRedGoalColor;
		}

		return m_BlueGoalColor.a > 0.0f ? m_BlueGoalColor : m_DefaultBlueGoalColor;
	}

	private void UpdateCountdown()
	{
		if (m_MatchManager == null || m_CountdownText == null) return;
		bool visible = m_MatchManager.IsSpawned && m_MatchManager.MatchState == MatchManager.EMatchState.Countdown;
		m_CountdownText.enabled = visible;
		if (!visible)
		{
			m_LastCountdownSeconds = -1;
			return;
		}

		// サーバー時刻から表示を算出し、数値が変化したときだけテキストを更新します。
		int seconds = Mathf.Max(1, m_MatchManager.CountdownRemainingSeconds);
		if (seconds != m_LastCountdownSeconds)
		{
			m_LastCountdownSeconds = seconds;
			m_CountdownText.SetText("{0}", seconds);
		}
	}

	private void UpdateRedScore(int score)
	{
		if (m_RedScoreText != null)
		{
			m_RedScoreText.SetText("{0}", score);
		}
	}

	private void UpdateBlueScore(int score)
	{
		if (m_BlueScoreText != null)
		{
			m_BlueScoreText.SetText("{0}", score);
		}
	}
}
