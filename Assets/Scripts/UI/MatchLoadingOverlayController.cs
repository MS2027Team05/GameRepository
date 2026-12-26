using System;
using DG.Tweening;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// LobbySceneからGameSceneへのシーン遷移中およびGameSceneでの準備完了待機中に共通のローディング表示と暗転を維持し、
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
		[SerializeField] private LoadingOverlayVisualController m_VisualController;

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

		public void ShowLoadingImmediate(
			LoadingOverlayVisualController.ELoadingMessageMode mode,
			float progress,
			bool immediateProgress)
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

			EnsureVisualController();
			m_VisualController?.SetDisplayState(mode, progress, immediateProgress);
		}

		public void SetVisualState(
			LoadingOverlayVisualController.ELoadingMessageMode mode,
			float progress,
			bool immediateProgress)
		{
			EnsureVisualController();
			m_VisualController?.SetDisplayState(mode, progress, immediateProgress);
		}

		public void SetTargetProgress(float progress)
		{
			EnsureVisualController();
			m_VisualController?.SetTargetProgress(progress);
		}

		public void HideLoadingContentImmediate()
		{
			if (m_LoadingContentGroup != null)
			{
				m_LoadingContentGroup.DOKill();
				m_LoadingContentGroup.alpha = 0f;
			}

			DisableLoadingContentRootSafely();
		}

		public void HideAllImmediate()
		{
			HideLoadingContentImmediate();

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

		private void EnsureVisualController()
		{
			if (m_VisualController != null)
			{
				return;
			}

			if (m_LoadingContentRoot != null)
			{
				m_VisualController = m_LoadingContentRoot.GetComponentInChildren<LoadingOverlayVisualController>(true);
			}
		}

		private void DisableLoadingContentRootSafely()
		{
			if (m_LoadingContentRoot == null)
			{
				return;
			}

			if (m_Canvas != null && m_LoadingContentRoot == m_Canvas.gameObject)
			{
				Debug.LogWarning("[MatchLoadingOverlayController] m_LoadingContentRootにCanvas本体が設定されているため、Canvasの非アクティブ化をスキップしました。LoadingContent等の子要素を指定してください。");
				return;
			}

			m_LoadingContentRoot.SetActive(false);
		}
	}

	private const float m_DefaultLoadingTextFadeDuration = 0.25f;
	private const float m_DefaultShortWipeDuration = 0.25f;
	private static readonly string[] m_FallbackNonMatchSceneNames = { "TitleScene", "LobbyScene", "ResultScene" };

	[Header("Display 1 (メイン画面) オーバーレイ")]
	[SerializeField] private DisplayOverlaySlot m_PrimaryOverlay;

	[Header("Display 2 (観戦モニター) オーバーレイ(任意)")]
	[SerializeField] private DisplayOverlaySlot m_SecondaryOverlay;

	[Header("演出時間設定")]
	[Tooltip("Loading表示を消すフェード時間(秒、0以下で既定値0.25秒)")]
	[SerializeField] private float m_LoadingTextFadeDuration;

	[Tooltip("ローディング解除時のワイプ開き時間(秒、0以下でBGのSceneTransitionEffectのDurationを使用)")]
	[SerializeField] private float m_RevealWipeDuration;

	[Tooltip("カット間・終了時の短いワイプに使う片道時間(秒、0以下で既定値0.25秒)")]
	[SerializeField] private float m_ShortWipeDuration;

	[Header("イージング設定")]
	[Tooltip("シーン遷移後のローディング解除ワイプに使うイージング(Unset時はBG側SceneTransitionEffectの設定を使用)")]
	[SerializeField] private Ease m_RevealWipeEase;

	[Tooltip("カットシーン終了時・カット間・リプレイ終了時の短いワイプに使うイージング(Unset時はBG側SceneTransitionEffectの設定を使用)")]
	[SerializeField] private Ease m_ShortWipeEase;

	[Header("非試合シーン判定設定")]
	[Tooltip("ローディング自動非表示対象となるメニュー/リザルト系シーン名(未設定時はTitleScene/LobbyScene/ResultScene)")]
	[SerializeField] private string[] m_NonMatchSceneNames;

	public static MatchLoadingOverlayController Instance { get; private set; }

	/// <summary>
	/// ローディング待機幕またはトランジションが現在画面を覆っているかを取得します。
	/// </summary>
	public bool IsBlockingOverlayActive => m_IsLoadingVisible || m_IsTransitionRunning || m_IsScreenCoveredForRestart;

	private bool m_IsLoadingVisible;
	private bool m_IsTransitionRunning;
	private bool m_IsScreenCoveredForRestart;
	private bool m_IsSceneTransitionLoading;
	private bool m_HasCompletedLocalSceneLoad;
	private float m_PendingRestartWipeInDuration;
	private MatchManager m_SubscribedMatchManager;
	private NetworkSceneManager m_SubscribedNetworkSceneManager;
	private NetworkManager m_SubscribedNetworkManager;
	private AsyncOperation m_ActiveLoadOperation;
	private Tween m_RevealSequenceTween;

	private void Awake()
	{
		if (Instance != null && Instance != this)
		{
			Destroy(gameObject);
			return;
		}

		Instance = this;
		SceneManager.sceneLoaded += HandleSceneLoaded;

		if (ShouldStartHiddenInScene(SceneManager.GetActiveScene().name))
		{
			HideImmediate();
		}
		else
		{
			InitializeOverlaysForLoading(
				LoadingOverlayVisualController.ELoadingMessageMode.WaitingForPlayers,
				1f,
				true);
		}
	}

	private void Start()
	{
		RefreshSecondaryDisplayVisibility();
		TrySubscribeNetworkEvents();
		TrySubscribeMatchManager();

		bool isNetworkListening = NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;
		if (!m_IsSceneTransitionLoading && !isNetworkListening && MatchManager.Instance == null)
		{
			HideImmediate();
		}
	}

	private void Update()
	{
		if (m_SubscribedNetworkSceneManager == null || m_SubscribedNetworkManager == null)
		{
			TrySubscribeNetworkEvents();
		}

		if (MatchManager.Instance != m_SubscribedMatchManager)
		{
			TrySubscribeMatchManager();
		}

		UpdateSceneLoadProgress();
	}

	private void OnDestroy()
	{
		m_RevealSequenceTween?.Kill();
		SceneManager.sceneLoaded -= HandleSceneLoaded;
		UnsubscribeNetworkEvents();
		UnsubscribeMatchManager();

		if (Instance == this)
		{
			Instance = null;
		}
	}

	/// <summary>
	/// ロビー等からGameSceneへのシーン遷移ロード開始時に呼び出し、シーンを跨いで共通ローディング表示を維持します。
	/// </summary>
	public void BeginSceneTransitionLoading()
	{
		if (m_IsSceneTransitionLoading)
		{
			return;
		}

		if (transform.parent != null)
		{
			transform.SetParent(null, true);
		}
		DontDestroyOnLoad(gameObject);

		m_RevealSequenceTween?.Kill();
		m_IsTransitionRunning = false;
		m_IsScreenCoveredForRestart = false;
		m_IsSceneTransitionLoading = true;
		m_HasCompletedLocalSceneLoad = false;
		m_IsLoadingVisible = true;

		TrySubscribeNetworkEvents();

		if (m_ActiveLoadOperation != null && m_ActiveLoadOperation.isDone)
		{
			m_HasCompletedLocalSceneLoad = true;
			ShowOverlays(
				LoadingOverlayVisualController.ELoadingMessageMode.WaitingForPlayers,
				1f,
				false);
		}
		else
		{
			float initialProgress = ResolveOperationProgress(m_ActiveLoadOperation);
			ShowOverlays(
				LoadingOverlayVisualController.ELoadingMessageMode.Loading,
				initialProgress,
				true);
		}
	}

	/// <summary>
	/// 待機中のローディング幕を表示状態へ戻します(他プレイヤー待機状態・進捗100%)。
	/// </summary>
	public void ShowLoadingImmediate()
	{
		m_RevealSequenceTween?.Kill();
		m_IsTransitionRunning = false;
		m_IsScreenCoveredForRestart = false;
		m_IsSceneTransitionLoading = false;
		m_HasCompletedLocalSceneLoad = false;
		m_ActiveLoadOperation = null;
		m_IsLoadingVisible = true;

		ShowOverlays(
			LoadingOverlayVisualController.ELoadingMessageMode.WaitingForPlayers,
			1f,
			true);
	}

	/// <summary>
	/// ローディング表示と暗転を即座に解除します(スキップ・フェイルセーフ用)。
	/// </summary>
	public void HideImmediate()
	{
		m_RevealSequenceTween?.Kill();
		m_IsTransitionRunning = false;
		m_IsScreenCoveredForRestart = false;
		m_IsSceneTransitionLoading = false;
		m_HasCompletedLocalSceneLoad = false;
		m_ActiveLoadOperation = null;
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
		m_IsSceneTransitionLoading = false;
		m_HasCompletedLocalSceneLoad = false;
		m_ActiveLoadOperation = null;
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
		m_PrimaryOverlay?.HideLoadingContentImmediate();
		m_SecondaryOverlay?.HideLoadingContentImmediate();

		if (m_PrimaryOverlay == null || m_PrimaryOverlay.TransitionEffect == null)
		{
			m_IsTransitionRunning = false;
			m_IsScreenCoveredForRestart = false;
			onScreenCovered?.Invoke();
			return;
		}

		if (IsSecondaryOverlayAvailable() && m_SecondaryOverlay.TransitionEffect != null)
		{
			m_SecondaryOverlay.TransitionEffect.PlayTransitionOut(halfDuration, 0f, m_ShortWipeEase);
		}

		m_PrimaryOverlay.TransitionEffect.PlayTransitionOut(halfDuration, 0f, m_ShortWipeEase, () =>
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
		m_PrimaryOverlay?.HideLoadingContentImmediate();
		m_SecondaryOverlay?.HideLoadingContentImmediate();

		if (m_PrimaryOverlay == null || m_PrimaryOverlay.TransitionEffect == null)
		{
			m_IsTransitionRunning = false;
			onCompleted?.Invoke();
			return;
		}

		if (IsSecondaryOverlayAvailable() && m_SecondaryOverlay.TransitionEffect != null)
		{
			m_SecondaryOverlay.TransitionEffect.PlayTransitionIn(halfDuration, 0f, m_ShortWipeEase);
		}

		m_PrimaryOverlay.TransitionEffect.PlayTransitionIn(halfDuration, 0f, m_ShortWipeEase, () =>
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

	private void InitializeOverlaysForLoading(
		LoadingOverlayVisualController.ELoadingMessageMode mode,
		float initialProgress,
		bool immediateProgress)
	{
		m_IsLoadingVisible = true;
		m_IsTransitionRunning = false;
		ShowOverlays(mode, initialProgress, immediateProgress);
	}

	private void ShowOverlays(
		LoadingOverlayVisualController.ELoadingMessageMode mode,
		float progress,
		bool immediateProgress)
	{
		m_PrimaryOverlay?.ShowLoadingImmediate(mode, progress, immediateProgress);
		RefreshSecondaryDisplayVisibility();
		if (IsSecondaryOverlayAvailable())
		{
			m_SecondaryOverlay.ShowLoadingImmediate(mode, progress, immediateProgress);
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
			m_SecondaryOverlay.TransitionEffect.PlayTransitionIn(wipeDuration, 0f, m_RevealWipeEase);
		}

		if (m_PrimaryOverlay != null && m_PrimaryOverlay.TransitionEffect != null)
		{
			m_PrimaryOverlay.TransitionEffect.PlayTransitionIn(wipeDuration, 0f, m_RevealWipeEase, () =>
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

	private void UpdateSceneLoadProgress()
	{
		if (!m_IsSceneTransitionLoading || m_HasCompletedLocalSceneLoad || m_ActiveLoadOperation == null)
		{
			return;
		}

		if (m_ActiveLoadOperation.isDone)
		{
			CompleteLocalSceneLoadPhase();
			return;
		}

		float normalizedProgress = ResolveOperationProgress(m_ActiveLoadOperation);
		m_PrimaryOverlay?.SetTargetProgress(normalizedProgress);
		if (IsSecondaryOverlayAvailable())
		{
			m_SecondaryOverlay.SetTargetProgress(normalizedProgress);
		}
	}

	private static float ResolveOperationProgress(AsyncOperation operation)
	{
		if (operation == null)
		{
			return 0f;
		}

		return operation.isDone ? 1f : Mathf.Clamp01(operation.progress / 0.9f);
	}

	private void CompleteLocalSceneLoadPhase()
	{
		if (m_HasCompletedLocalSceneLoad)
		{
			return;
		}

		m_HasCompletedLocalSceneLoad = true;
		m_ActiveLoadOperation = null;

		m_PrimaryOverlay?.SetVisualState(
			LoadingOverlayVisualController.ELoadingMessageMode.WaitingForPlayers,
			1f,
			false);
		if (IsSecondaryOverlayAvailable())
		{
			m_SecondaryOverlay.SetVisualState(
				LoadingOverlayVisualController.ELoadingMessageMode.WaitingForPlayers,
				1f,
				false);
		}
	}

	private void TrySubscribeNetworkEvents()
	{
		NetworkManager nm = NetworkManager.Singleton;
		if (nm == null)
		{
			return;
		}

		if (m_SubscribedNetworkManager != nm)
		{
			if (m_SubscribedNetworkManager != null)
			{
				m_SubscribedNetworkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
			}
			m_SubscribedNetworkManager = nm;
			m_SubscribedNetworkManager.OnClientDisconnectCallback += HandleClientDisconnected;
		}

		NetworkSceneManager sceneManager = nm.SceneManager;
		if (sceneManager != null && m_SubscribedNetworkSceneManager != sceneManager)
		{
			if (m_SubscribedNetworkSceneManager != null)
			{
				m_SubscribedNetworkSceneManager.OnSceneEvent -= HandleNetworkSceneEvent;
			}
			m_SubscribedNetworkSceneManager = sceneManager;
			m_SubscribedNetworkSceneManager.OnSceneEvent += HandleNetworkSceneEvent;
		}
	}

	private void UnsubscribeNetworkEvents()
	{
		if (m_SubscribedNetworkSceneManager != null)
		{
			m_SubscribedNetworkSceneManager.OnSceneEvent -= HandleNetworkSceneEvent;
			m_SubscribedNetworkSceneManager = null;
		}

		if (m_SubscribedNetworkManager != null)
		{
			m_SubscribedNetworkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
			m_SubscribedNetworkManager = null;
		}
	}

	private void HandleNetworkSceneEvent(SceneEvent sceneEvent)
	{
		if (sceneEvent == null || NetworkManager.Singleton == null)
		{
			return;
		}

		if (sceneEvent.ClientId != NetworkManager.Singleton.LocalClientId)
		{
			return;
		}

		if (IsNonMatchScene(sceneEvent.SceneName))
		{
			return;
		}

		if (sceneEvent.SceneEventType == SceneEventType.Load)
		{
			m_ActiveLoadOperation = sceneEvent.AsyncOperation;
			return;
		}

		if (sceneEvent.SceneEventType == SceneEventType.LoadComplete && m_IsSceneTransitionLoading)
		{
			CompleteLocalSceneLoadPhase();
		}
	}

	private void HandleClientDisconnected(ulong clientId)
	{
		if (NetworkManager.Singleton == null || NetworkManager.Singleton.IsServer)
		{
			return;
		}

		if (clientId != NetworkManager.Singleton.LocalClientId && clientId != NetworkManager.ServerClientId)
		{
			return;
		}

		if (m_IsSceneTransitionLoading)
		{
			HideImmediate();
		}
	}

	private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
	{
		UnsubscribeMatchManager();

		if (IsNonMatchScene(scene.name))
		{
			HideImmediate();
			return;
		}

		RefreshSecondaryDisplayVisibility();

		if (m_IsSceneTransitionLoading)
		{
			CompleteLocalSceneLoadPhase();
		}
		else if (!IsBlockingOverlayActive &&
			NetworkManager.Singleton != null &&
			NetworkManager.Singleton.IsListening)
		{
			ShowLoadingImmediate();
		}

		TrySubscribeMatchManager();
	}

	private bool ShouldStartHiddenInScene(string sceneName)
	{
		return IsNonMatchScene(sceneName) ||
			FindFirstObjectByType<LobbyManager>(FindObjectsInactive.Include) != null;
	}

	private bool IsNonMatchScene(string sceneName)
	{
		if (string.IsNullOrEmpty(sceneName))
		{
			return false;
		}

		string[] targets = (m_NonMatchSceneNames != null && m_NonMatchSceneNames.Length > 0)
			? m_NonMatchSceneNames
			: m_FallbackNonMatchSceneNames;

		for (int i = 0; i < targets.Length; i++)
		{
			if (!string.IsNullOrEmpty(targets[i]) &&
				string.Equals(sceneName, targets[i], StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	private void TrySubscribeMatchManager()
	{
		if (MatchManager.Instance == null)
		{
			return;
		}

		if (m_SubscribedMatchManager == MatchManager.Instance)
		{
			return;
		}

		UnsubscribeMatchManager();
		m_SubscribedMatchManager = MatchManager.Instance;
		m_SubscribedMatchManager.MatchStateChanged += HandleMatchStateChanged;
		HandleMatchStateChanged(m_SubscribedMatchManager.MatchState);
	}

	private void UnsubscribeMatchManager()
	{
		if (m_SubscribedMatchManager != null)
		{
			m_SubscribedMatchManager.MatchStateChanged -= HandleMatchStateChanged;
			m_SubscribedMatchManager = null;
		}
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

		// チュートリアル開始時や、カットシーンを経由しない開始時にローディング幕を解除します。
		if ((state == MatchManager.EMatchState.Tutorial ||
			state == MatchManager.EMatchState.Countdown || state == MatchManager.EMatchState.Playing) &&
			m_IsLoadingVisible &&
			!OpeningCutscenePlayer.IsCutsceneActive)
		{
			RevealWithWipe();
		}
	}
}
