using UnityEngine;

/// <summary>
/// MatchManagerが同期する残り時間とチーム得点をHUDへ表示します。
/// </summary>
public class MatchHudController : MonoBehaviour
{
	private const string m_DefaultReadyMessage = "Ready...";
	private const string m_DefaultGoMessage = "Go!";
	private const float m_DefaultGoDisplayDuration = 0.8f;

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
	[Header("リプレイ演出中の文字(任意)")]
	[Tooltip("リプレイ表記の文字と背景板をまとめて表示切替する場合の親オブジェクト(任意)。")]
	[SerializeField] private GameObject m_ReplayBannerRoot;
	[SerializeField] private TMPro.TMP_Text m_ReplayMessageText;
	[SerializeField] private string m_ReplayMessage;

	[Header("ゴール演出アニメーション")]
	[SerializeField] private Transform m_GoalAnnouncementRoot;
	[SerializeField] private CanvasGroup m_GoalAnnouncementCanvasGroup;
	[SerializeField] private UnityEngine.UI.Image m_GoalAnnouncementImage;

	[SerializeField] private Sprite m_RedGoalSprite;
	[SerializeField] private Sprite m_BlueGoalSprite;

	[SerializeField, Min(0.01f)]
	private float m_GoalAnimationDuration = 0.7f;

	[SerializeField, Min(1f)]
	private float m_GoalStartScale = 1.8f;

	private string m_LastDisplayedCountdownText;
	private bool m_HasTrackedMatchState;
	private MatchManager.EMatchState m_PreviousMatchState = MatchManager.EMatchState.Waiting;
	private double m_GoHideDeadline = -1d;
	private bool m_HasShownReplayMessage;

	private Coroutine m_GoalAnimationCoroutine;
	private Vector3 m_GoalOriginalScale;
	private bool m_WasGoalVisible;
	private Sprite m_LastGoalSprite;

	private void Awake()
	{
		if (m_GoalAnnouncementRoot != null)
		{
			m_GoalOriginalScale =
				m_GoalAnnouncementRoot.localScale;
		}

		if (m_GoalAnnouncementCanvasGroup != null)
		{
			m_GoalAnnouncementCanvasGroup.alpha = 0f;
		}

		if (m_GoalAnnouncementImage != null)
		{
			m_GoalAnnouncementImage.enabled = false;
		}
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
		if (m_GoalAnimationCoroutine != null)
		{
			StopCoroutine(m_GoalAnimationCoroutine);
			m_GoalAnimationCoroutine = null;
		}
		if (m_GoalAnnouncementImage != null)
		{
			m_GoalAnnouncementImage.enabled = false;
		}
		m_WasGoalVisible = false;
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
		if (m_GoalAnnouncementImage == null) return;

		bool visible =
			m_MatchManager != null &&
			m_MatchManager.IsSpawned &&
			m_MatchManager.MatchState ==
				MatchManager.EMatchState.GoalCelebration;

		if (!visible)
		{
			m_GoalAnnouncementImage.enabled = false;
			m_WasGoalVisible = false;

			if (m_GoalAnimationCoroutine != null)
			{
				StopCoroutine(m_GoalAnimationCoroutine);
				m_GoalAnimationCoroutine = null;
			}

			return;
		}

		Sprite goalSprite = m_MatchManager.GoalScoringTeam switch
		{
			ETeamType.Red => m_RedGoalSprite,
			ETeamType.Blue => m_BlueGoalSprite,
			_ => null,
		};

		if (goalSprite == null)
		{
			m_GoalAnnouncementImage.enabled = false;
			return;
		}

		bool isNewAnnouncement =
			!m_WasGoalVisible ||
			goalSprite != m_LastGoalSprite;

		m_GoalAnnouncementImage.sprite = goalSprite;
		m_GoalAnnouncementImage.enabled = true;

		if (isNewAnnouncement)
		{
			m_WasGoalVisible = true;
			m_LastGoalSprite = goalSprite;

			if (m_GoalAnimationCoroutine != null)
			{
				StopCoroutine(m_GoalAnimationCoroutine);
			}

			m_GoalAnimationCoroutine =
				StartCoroutine(PlayGoalAnnouncement());
		}
	}

	private System.Collections.IEnumerator PlayGoalAnnouncement()
	{
		Transform target = m_GoalAnnouncementRoot;

		if (target == null)
		{
			target = m_GoalAnnouncementImage.transform;
		}

		Vector3 originalScale =
			m_GoalAnnouncementRoot != null
				? m_GoalOriginalScale
				: target.localScale;

		Vector3 startScale =
			originalScale * m_GoalStartScale;

		target.localScale = startScale;

		if (m_GoalAnnouncementCanvasGroup != null)
		{
			m_GoalAnnouncementCanvasGroup.alpha = 0f;
		}

		float elapsed = 0f;
		float duration = Mathf.Max(0.01f, m_GoalAnimationDuration);

		while (elapsed < duration)
		{
			elapsed += Time.unscaledDeltaTime;

			float t = Mathf.Clamp01(elapsed / duration);
			float easedT = 1f - Mathf.Pow(1f - t, 3f);

			target.localScale = Vector3.Lerp(
				startScale,
				originalScale,
				easedT
			);

			if (m_GoalAnnouncementCanvasGroup != null)
			{
				m_GoalAnnouncementCanvasGroup.alpha = easedT;
			}

			yield return null;
		}

		target.localScale = originalScale;

		if (m_GoalAnnouncementCanvasGroup != null)
		{
			m_GoalAnnouncementCanvasGroup.alpha = 1f;
		}

		m_GoalAnimationCoroutine = null;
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
