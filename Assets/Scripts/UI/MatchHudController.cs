using UnityEngine;

/// <summary>
/// MatchManagerが同期する残り時間とチーム得点をHUDへ表示します。
/// </summary>
public class MatchHudController : MonoBehaviour
{
	[SerializeField] private MatchManager m_MatchManager;
	[SerializeField] private TMPro.TMP_Text m_RemainingTimeText;
	[SerializeField] private TMPro.TMP_Text m_RedScoreText;
	[SerializeField] private TMPro.TMP_Text m_BlueScoreText;
	[SerializeField] private TMPro.TMP_Text m_CountdownText;
	[Header("得点演出中の文字")]
	[SerializeField] private TMPro.TMP_Text m_GoalMessageText;
	[Tooltip("Redチームが得点した際に表示する文言を設定します。")]
	[SerializeField, TextArea] private string m_RedGoalMessage;
	[Tooltip("Blueチームが得点した際に表示する文言を設定します。")]
	[SerializeField, TextArea] private string m_BlueGoalMessage;
	[Header("リプレイ演出中の文字(任意)")]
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

	private string m_LastGoalMessage;
	private int m_LastCountdownSeconds = -1;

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
		if (m_GoalMessageText != null) m_GoalMessageText.enabled = false;
		if (m_ReplayMessageText != null) m_ReplayMessageText.enabled = false;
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
		if (m_ReplayMessageText == null) return;
		bool visible = m_MatchManager != null && m_MatchManager.IsSpawned &&
			m_MatchManager.MatchState == MatchManager.EMatchState.GoalReplay;
		m_ReplayMessageText.enabled = visible;
		if (visible && !string.IsNullOrWhiteSpace(m_ReplayMessage))
		{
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
