using System;
using DG.Tweening;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// GameScene遷移直後から全端末の準備完了までローディング表示と暗転を維持し、
/// カットシーン開始時のワイプ解除およびカット間の短いワイプ演出を統括します。
/// </summary>
public class MatchLoadingOverlayController : MonoBehaviour
{
	[Serializable]
	private class DisplayOverlaySlot
	{
		[SerializeField] private Canvas m_Canvas;
		[SerializeField] private SceneTransitionEffect m_TransitionEffect;
		[SerializeField] private CanvasGroup m_LoadingContentGroup;
		[SerializeField] private GameObject m_LoadingContentRoot;

		public Canvas Canvas => m_Canvas;
		public SceneTransitionEffect TransitionEffect => m_TransitionEffect;

		public void SetActive(bool active, int targetDisplayIndex = -1)
		{
			if (m_Canvas != null)
			{
				if (targetDisplayIndex >= 0)
				{
					m_Canvas.targetDisplay = targetDisplayIndex;
				}
				m_Canvas.gameObject.SetActive(active);
			}
		}

		public void ShowLoadingImmediate()
		{
			if (m_Canvas != null)
			{
				m_Canvas.gameObject.SetActive(true);
			}

			if (m_TransitionEffect != null)
			{
				m_TransitionEffect.ShowOpaqueImmediate();
			}

			if (m_LoadingContentRoot != null)
			{
				m_LoadingContentRoot.SetActive(true);
			}

			if (m_LoadingContentGroup != null)
			{
				m_LoadingContentGroup.DOKill();
				m_LoadingContentGroup.alpha = 1f;
			}
		}

		public void HideAllImmediate()
		{
			if (m_LoadingContentGroup != null)
			{
				m_LoadingContentGroup.DOKill();
				m_LoadingContentGroup.alpha = 0f;
			}

			DisableLoadingContentRootSafely();

			if (m_TransitionEffect != null)
			{
				m_TransitionEffect.HideImmediate();
			}
		}

		public Tween FadeOutLoadingContent(float duration)
		{
			if (m_LoadingContentGroup != null && m_LoadingContentGroup.gameObject.activeInHierarchy)
			{
				m_LoadingContentGroup.DOKill();
				return m_LoadingContentGroup.DOFade(0f, duration)
					.OnComplete(DisableLoadingContentRootSafely);
			}

			DisableLoadingContentRootSafely();
			return null;
		}

		private void DisableLoadingContentRootSafely()
		{
			if (m_LoadingContentRoot == null)
			{
				return;
			}

			if (m_Canvas != null && m_LoadingContentRoot == m_Canvas.gameObject)
			{
				Debug.LogWarning("[MatchLoadingOverlayController] m_LoadingContentRootにCanvas本体が設定されているため、Canvasの非アクティブ化をスキップしました。LoadText等の子要素を指定してください。");
				return;
			}

			m_LoadingContentRoot.SetActive(false);
		}
	}

	private const float m_DefaultLoadingTextFadeDuration = 0.25f;
	private const float m_DefaultShortWipeDuration = 0.25f;

	[Header("Display 1 (メイン画面) オーバーレイ")]
	[SerializeField] private DisplayOverlaySlot m_PrimaryOverlay;

	[Header("Display 2 (観戦モニター) オーバーレイ(任意)")]
	[SerializeField] private DisplayOverlaySlot m_SecondaryOverlay;

	[Header("演出時間設定")]
	[Tooltip("Loadingテキストを消すフェード時間(秒、0以下で既定値0.25秒)")]
	[SerializeField] private float m_LoadingTextFadeDuration;

	[Tooltip("ローディング解除時のワイプ開き時間(秒、0以下でBGのSceneTransitionEffectのDurationを使用)")]
	[SerializeField] private float m_RevealWipeDuration;

	[Tooltip("カット間・終了時の短いワイプに使う片道時間(秒、0以下で既定値0.25秒)")]
	[SerializeField] private float m_ShortWipeDuration;

	public static MatchLoadingOverlayController Instance { get; private set; }

	/// <summary>
	/// ローディング待機幕またはトランジションが現在画面を覆っているかを取得します。
	/// </summary>
	public bool IsBlockingOverlayActive => m_IsLoadingVisible || m_IsTransitionRunning || m_IsScreenCoveredForRestart;

	private bool m_IsLoadingVisible;
	private bool m_IsTransitionRunning;
	private bool m_IsScreenCoveredForRestart;
	private float m_PendingRestartWipeInDuration;
	private bool m_HasSubscribedMatchManager;
	private Tween m_RevealSequenceTween;

	private void Awake()
	{
		if (Instance != null && Instance != this)
		{
			Destroy(gameObject);
			return;
		}

		Instance = this;
		InitializeOverlaysForLoading();
	}

	private void Start()
	{
		RefreshSecondaryDisplayVisibility();
		TrySubscribeMatchManager();

		bool isNetworkListening = NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;
		if (!isNetworkListening && MatchManager.Instance == null)
		{
			HideImmediate();
		}
	}

	private void Update()
	{
		if (!m_HasSubscribedMatchManager)
		{
			TrySubscribeMatchManager();
		}
	}

	private void OnDestroy()
	{
		m_RevealSequenceTween?.Kill();
		if (MatchManager.Instance != null && m_HasSubscribedMatchManager)
		{
			MatchManager.Instance.MatchStateChanged -= HandleMatchStateChanged;
		}

		if (Instance == this)
		{
			Instance = null;
		}
	}

	/// <summary>
	/// 待機中のローディング幕を表示状態へ戻します。
	/// </summary>
	public void ShowLoadingImmediate()
	{
		m_RevealSequenceTween?.Kill();
		m_IsTransitionRunning = false;
		m_IsScreenCoveredForRestart = false;
		m_IsLoadingVisible = true;
		m_PrimaryOverlay?.ShowLoadingImmediate();
		RefreshSecondaryDisplayVisibility();
		if (IsSecondaryOverlayAvailable())
		{
			m_SecondaryOverlay.ShowLoadingImmediate();
		}
	}

	/// <summary>
	/// ローディング表示と暗転を即座に解除します(スキップ・フェイルセーフ用)。
	/// </summary>
	public void HideImmediate()
	{
		m_RevealSequenceTween?.Kill();
		m_IsTransitionRunning = false;
		m_IsScreenCoveredForRestart = false;
		m_IsLoadingVisible = false;
		m_PrimaryOverlay?.HideAllImmediate();
		m_SecondaryOverlay?.HideAllImmediate();
	}

	/// <summary>
	/// Loading表示をフェードアウトしたあと、ワイプインでシーンを開きます。
	/// </summary>
	public void RevealWithWipe(Action onWipeStarted = null, Action onWipeCompleted = null)
	{
		m_RevealSequenceTween?.Kill();
		m_IsLoadingVisible = false;
		m_IsScreenCoveredForRestart = false;
		m_IsTransitionRunning = true;

		float fadeDuration = m_LoadingTextFadeDuration > 0.01f
			? m_LoadingTextFadeDuration
			: m_DefaultLoadingTextFadeDuration;

		Tween primaryFade = m_PrimaryOverlay != null ? m_PrimaryOverlay.FadeOutLoadingContent(fadeDuration) : null;
		if (IsSecondaryOverlayAvailable())
		{
			m_SecondaryOverlay.FadeOutLoadingContent(fadeDuration);
		}

		if (primaryFade != null)
		{
			m_RevealSequenceTween = primaryFade.OnComplete(() => BeginRevealWipeIn(onWipeStarted, onWipeCompleted));
		}
		else
		{
			BeginRevealWipeIn(onWipeStarted, onWipeCompleted);
		}
	}

	/// <summary>
	/// 短いワイプアウトで画面を覆い、コールバック実行後に短いワイプインで開きます。
	/// </summary>
	public void PlayShortWipeBetweenCuts(
		float durationOverride,
		Action onScreenCovered,
		Action onCompleted = null)
	{
		PlayShortWipeOut(
			durationOverride,
			() =>
			{
				onScreenCovered?.Invoke();
				PlayShortWipeIn(durationOverride, onCompleted);
			},
			waitUntilMatchRestart: false);
	}

	/// <summary>
	/// 短いワイプアウトで画面を閉じ、完全に覆ったタイミングでコールバックを呼び出します。
	/// waitUntilMatchRestart が true の場合、試合リスタート(Countdown)遷移まで暗転を維持します。
	/// </summary>
	public void PlayShortWipeOut(
		float durationOverride,
		Action onScreenCovered,
		bool waitUntilMatchRestart = false)
	{
		float halfDuration = ResolveShortWipeHalfDuration(durationOverride);

		m_RevealSequenceTween?.Kill();
		m_IsLoadingVisible = false;
		m_IsTransitionRunning = true;
		m_IsScreenCoveredForRestart = waitUntilMatchRestart;
		m_PendingRestartWipeInDuration = halfDuration;

		if (m_PrimaryOverlay == null || m_PrimaryOverlay.TransitionEffect == null)
		{
			m_IsTransitionRunning = false;
			m_IsScreenCoveredForRestart = false;
			onScreenCovered?.Invoke();
			return;
		}

		if (IsSecondaryOverlayAvailable() && m_SecondaryOverlay.TransitionEffect != null)
		{
			m_SecondaryOverlay.TransitionEffect.PlayTransitionOut(halfDuration, 0f);
		}

		m_PrimaryOverlay.TransitionEffect.PlayTransitionOut(halfDuration, 0f, () =>
		{
			m_IsTransitionRunning = false;
			onScreenCovered?.Invoke();
		});
	}

	/// <summary>
	/// 暗転状態から短いワイプインで画面を開きます。
	/// </summary>
	public void PlayShortWipeIn(float durationOverride, Action onCompleted = null)
	{
		float halfDuration = ResolveShortWipeHalfDuration(durationOverride);

		m_RevealSequenceTween?.Kill();
		m_IsLoadingVisible = false;
		m_IsScreenCoveredForRestart = false;
		m_IsTransitionRunning = true;

		if (m_PrimaryOverlay == null || m_PrimaryOverlay.TransitionEffect == null)
		{
			m_IsTransitionRunning = false;
			onCompleted?.Invoke();
			return;
		}

		if (IsSecondaryOverlayAvailable() && m_SecondaryOverlay.TransitionEffect != null)
		{
			m_SecondaryOverlay.TransitionEffect.PlayTransitionIn(halfDuration, 0f);
		}

		m_PrimaryOverlay.TransitionEffect.PlayTransitionIn(halfDuration, 0f, () =>
		{
			m_IsTransitionRunning = false;
			onCompleted?.Invoke();
		});
	}

	private float ResolveShortWipeHalfDuration(float durationOverride)
	{
		if (durationOverride > 0.01f)
		{
			return durationOverride;
		}

		return m_ShortWipeDuration > 0.01f ? m_ShortWipeDuration : m_DefaultShortWipeDuration;
	}

	private void InitializeOverlaysForLoading()
	{
		m_IsLoadingVisible = true;
		m_IsTransitionRunning = false;
		m_PrimaryOverlay?.ShowLoadingImmediate();
		if (m_SecondaryOverlay != null)
		{
			m_SecondaryOverlay.ShowLoadingImmediate();
		}
	}

	private void RefreshSecondaryDisplayVisibility()
	{
		if (m_SecondaryOverlay == null)
		{
			return;
		}

		bool shouldUseSecondary = IsSecondaryOverlayAvailable();
		m_SecondaryOverlay.SetActive(shouldUseSecondary, 1);
	}

	private bool IsSecondaryOverlayAvailable()
	{
		if (m_SecondaryOverlay == null || m_SecondaryOverlay.Canvas == null)
		{
			return false;
		}

		bool isServer = NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
		return isServer && Display.displays.Length > 1;
	}

	private void BeginRevealWipeIn(Action onWipeStarted, Action onWipeCompleted)
	{
		onWipeStarted?.Invoke();

		float wipeDuration = m_RevealWipeDuration > 0.01f ? m_RevealWipeDuration : -1f;

		if (IsSecondaryOverlayAvailable() && m_SecondaryOverlay.TransitionEffect != null)
		{
			m_SecondaryOverlay.TransitionEffect.PlayTransitionIn(wipeDuration, 0f);
		}

		if (m_PrimaryOverlay != null && m_PrimaryOverlay.TransitionEffect != null)
		{
			m_PrimaryOverlay.TransitionEffect.PlayTransitionIn(wipeDuration, 0f, () =>
			{
				m_IsTransitionRunning = false;
				onWipeCompleted?.Invoke();
			});
		}
		else
		{
			m_IsTransitionRunning = false;
			onWipeCompleted?.Invoke();
		}
	}

	private void TrySubscribeMatchManager()
	{
		if (MatchManager.Instance == null)
		{
			return;
		}

		MatchManager.Instance.MatchStateChanged -= HandleMatchStateChanged;
		MatchManager.Instance.MatchStateChanged += HandleMatchStateChanged;
		m_HasSubscribedMatchManager = true;

		HandleMatchStateChanged(MatchManager.Instance.MatchState);
	}

	private void HandleMatchStateChanged(MatchManager.EMatchState state)
	{
		// リプレイ終了後の暗転中にリスタート配置が完了しカウントダウン等へ進んだらワイプインで開く
		if (m_IsScreenCoveredForRestart &&
			(state == MatchManager.EMatchState.Countdown ||
			state == MatchManager.EMatchState.Playing ||
			state == MatchManager.EMatchState.Finished ||
			state == MatchManager.EMatchState.Waiting))
		{
			PlayShortWipeIn(m_PendingRestartWipeInDuration);
			return;
		}

		// カットシーンを経由せずCountdown/Playingへ進んだ場合もローディング幕を取り残さない
		if ((state == MatchManager.EMatchState.Countdown || state == MatchManager.EMatchState.Playing) &&
			m_IsLoadingVisible &&
			!OpeningCutscenePlayer.IsCutsceneActive)
		{
			RevealWithWipe();
		}
	}
}
