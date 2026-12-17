using DG.Tweening;
using UnityEngine;

/// <summary>
/// MatchManagerが同期する残り時間とチーム得点をHUDへ表示します。
/// </summary>
public class MatchHudController : MonoBehaviour
{
	private const string m_DefaultGoalBannerMessage = "GOAL!!!";
	private const string m_DefaultReadyMessage = "Ready...";
	private const string m_DefaultGoMessage = "Go!";
	private const float m_DefaultGoDisplayDuration = 0.8f;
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
	[Header("カウントダウン設定")]
	[Tooltip("カウントダウン中に表示する開始前文言です(未設定時はReady...)。")]
	[SerializeField] private string m_ReadyMessage;
	[Tooltip("試合開始直後に表示する文言です(未設定時はGo!)。")]
	[SerializeField] private string m_GoMessage;
	[Tooltip("Go!を表示し続ける秒数です(0以下で既定値0.8秒)。")]
	[SerializeField] private float m_GoDisplayDuration;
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
	private string m_LastDisplayedCountdownText;
	private bool m_HasTrackedMatchState;
	private MatchManager.EMatchState m_PreviousMatchState = MatchManager.EMatchState.Waiting;
	private double m_GoHideDeadline = -1d;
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
		if (m_CountdownText != null) m_CountdownText.enabled = false;
		m_HasTrackedMatchState = false;
		m_GoHideDeadline = -1d;
		m_LastDisplayedCountdownText = null;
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
			m_MatchManager.MatchState == MatchManager.EMatchState.GoalReplay &&
			!SpectatorDisplayManager.IsDisplay1Spectator;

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
		if (m_CountdownText == null)
		{
			return;
		}

		if (m_MatchManager == null || !m_MatchManager.IsSpawned)
		{
			m_CountdownText.enabled = false;
			m_HasTrackedMatchState = false;
			m_GoHideDeadline = -1d;
			m_LastDisplayedCountdownText = null;
			return;
		}

		MatchManager.EMatchState currentState = m_MatchManager.MatchState;
		if (!m_HasTrackedMatchState)
		{
			m_HasTrackedMatchState = true;
			m_PreviousMatchState = currentState;
		}

		if (currentState == MatchManager.EMatchState.Countdown)
		{
			m_GoHideDeadline = -1d;
			string readyText = !string.IsNullOrWhiteSpace(m_ReadyMessage) ? m_ReadyMessage : m_DefaultReadyMessage;
			if (m_LastDisplayedCountdownText != readyText)
			{
				m_LastDisplayedCountdownText = readyText;
				m_CountdownText.SetText(readyText);
			}

			m_CountdownText.enabled = true;
			m_PreviousMatchState = currentState;
			return;
		}

		if (currentState == MatchManager.EMatchState.Playing)
		{
			if (m_PreviousMatchState == MatchManager.EMatchState.Countdown)
			{
				float duration = m_GoDisplayDuration > 0.01f ? m_GoDisplayDuration : m_DefaultGoDisplayDuration;
				m_GoHideDeadline = Time.unscaledTimeAsDouble + duration;
			}

			if (m_GoHideDeadline > 0d && Time.unscaledTimeAsDouble < m_GoHideDeadline)
			{
				string goText = !string.IsNullOrWhiteSpace(m_GoMessage) ? m_GoMessage : m_DefaultGoMessage;
				if (m_LastDisplayedCountdownText != goText)
				{
					m_LastDisplayedCountdownText = goText;
					m_CountdownText.SetText(goText);
				}

				m_CountdownText.enabled = true;
				m_PreviousMatchState = currentState;
				return;
			}
		}

		m_GoHideDeadline = -1d;
		m_CountdownText.enabled = false;
		m_PreviousMatchState = currentState;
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
