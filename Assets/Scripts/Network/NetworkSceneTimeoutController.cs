using System;
using System.Collections.Generic;
using System.IO;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// ネットワーク経由のシーン同期遷移における <see cref="NetworkConfig.LoadSceneTimeOut"/> を
/// 遷移先シーンに応じて動的に切り替え、完了後に既定値へ復元するコントローラー。
/// GameScene 等のロード負荷が大きいシーンへの遷移時のみ長いタイムアウト時間を適用します。
/// </summary>
public class NetworkSceneTimeoutController : MonoBehaviour
{
	private const int m_FallbackDefaultTimeoutSeconds = 45;
	private const int m_FallbackHeavyTimeoutSeconds = 120;
	private static readonly string[] m_FallbackExtendedScenes = { "GameScene", "LevelDesignScene" };

	public static NetworkSceneTimeoutController Instance { get; private set; }

	[Header("タイムアウト秒数設定")]
	[Tooltip("通常のシーン遷移(Title->Lobby、Game->Result/Lobby等)に適用するタイムアウト秒数")]
	[SerializeField] private int m_DefaultLoadSceneTimeoutSeconds;

	[Tooltip("重量シーン(GameScene等)への遷移時に適用するタイムアウト秒数")]
	[SerializeField] private int m_HeavyLoadSceneTimeoutSeconds;

	[Header("長時間タイムアウト対象シーン名")]
	[Tooltip("長いタイムアウト秒数を適用するシーン名一覧(未設定時はGameScene/LevelDesignScene)")]
	[SerializeField] private string[] m_ExtendedTimeoutSceneNames;

	private NetworkSceneManager m_SubscribedSceneManager;
	private static NetworkSceneManager m_FallbackSubscribedSceneManager;

	// ゲーム進行から音声完了通知への依存をなくすための共通準備処理です。
	private const string m_AudioPreparationMessage = "MS.SceneAudioPreparation.v6";
	private const double m_AudioNetworkGraceSeconds = 0.25d;
	private static CustomMessagingManager m_AudioMessaging;
	private static NetworkSceneManager m_AudioSceneManager;
	private static string m_PendingSceneName;
	private static bool m_AudioLoadInProgress;
	private static double m_AudioLoadGuardDeadline;
	private static Scene m_PendingSourceScene;
	private static double m_AudioDeadline;
	private static Action<SceneEventProgressStatus> m_PendingCompleted;
	private static Action m_PendingBeforeLoad;
	private static Scene m_LocalPreparationScene;
	private static uint m_AudioSequence;
	private static uint m_LastRemoteAudioSequence;
	private static uint m_AudioSourceHash;
	private static bool m_LocalOverlayWasVisible;
	private static bool m_LocalOverlayShown;
	private static bool m_ShowLoadingForTransition;
	private static bool m_LocalAudioFinished;
	private static double m_LocalAudioDeadline;
	internal static event Action<bool> AudioPreparationChanged;

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
	private static void ResetAudioPreparation()
	{
		m_AudioMessaging = null;
		m_AudioSceneManager = null;
		m_PendingSceneName = null;
		m_AudioLoadInProgress = false;
		m_AudioLoadGuardDeadline = 0d;
		m_PendingSourceScene = default;
		m_AudioDeadline = 0d;
		m_PendingCompleted = null;
		m_PendingBeforeLoad = null;
		m_LocalPreparationScene = default;
		m_AudioSequence = 0;
		m_LastRemoteAudioSequence = 0;
		m_AudioSourceHash = 0;
		m_LocalOverlayWasVisible = false;
		m_LocalOverlayShown = false;
		m_ShowLoadingForTransition = false;
		m_LocalAudioFinished = false;
		m_LocalAudioDeadline = 0d;
		AudioPreparationChanged = null;
	}

	private static void TryBindAudioNetwork()
	{
		try { BindAudioNetwork(); }
		catch (Exception exception) { Debug.LogException(exception); }
	}

	private static void BindAudioNetwork()
	{
		var network = NetworkManager.Singleton;
		var messaging = network != null && network.IsListening ? network.CustomMessagingManager : null;
		var sceneManager = network != null && network.IsListening ? network.SceneManager : null;
		if (m_AudioMessaging != messaging)
		{
			m_AudioMessaging?.UnregisterNamedMessageHandler(m_AudioPreparationMessage);
			m_AudioMessaging = messaging;
			m_LastRemoteAudioSequence = 0;
			m_AudioMessaging?.RegisterNamedMessageHandler(m_AudioPreparationMessage, HandleAudioPreparation);
		}
		if (m_AudioSceneManager != sceneManager)
		{
			if (m_AudioSceneManager != null) m_AudioSceneManager.OnSceneEvent -= HandleAudioSceneEvent;
			m_AudioSceneManager = sceneManager;
			if (m_AudioSceneManager != null) m_AudioSceneManager.OnSceneEvent += HandleAudioSceneEvent;
		}
	}

	private static void SendAudioPreparation(bool prepare)
	{
		try { SendAudioPreparationInternal(prepare); }
		catch (Exception exception) { Debug.LogException(exception); }
	}

	private static void SendAudioPreparationInternal(bool prepare)
	{
		var network = NetworkManager.Singleton;
		if (network == null || !network.IsServer || m_AudioMessaging == null) return;
		using (var writer = new FastBufferWriter(sizeof(byte) + sizeof(uint) * 2, Allocator.Temp))
		{
			writer.WriteValueSafe((byte)(prepare ? (m_ShowLoadingForTransition ? 1 : 2) : 0));
			writer.WriteValueSafe(m_AudioSequence);
			writer.WriteValueSafe(m_AudioSourceHash);
			foreach (ulong id in network.ConnectedClientsIds)
			{
				if (id == NetworkManager.ServerClientId) continue;
				try
				{
					m_AudioMessaging.SendNamedMessage(m_AudioPreparationMessage, id, writer, NetworkDelivery.ReliableSequenced);
				}
				catch (Exception exception) { Debug.LogException(exception); }
			}
		}
	}

	private static void HandleAudioPreparation(ulong sender, FastBufferReader reader)
	{
		var network = NetworkManager.Singleton;
		if (network == null || network.IsServer || sender != NetworkManager.ServerClientId) return;
		if (!reader.TryBeginRead(sizeof(byte) + sizeof(uint) * 2)) return;
		reader.ReadValueSafe(out byte command);
		reader.ReadValueSafe(out uint sequence);
		reader.ReadValueSafe(out uint sourceHash);
		if (sourceHash != GetSceneNameHash(SceneManager.GetActiveScene().name)) return;
		if ((command == 1 || command == 2) && sequence > m_LastRemoteAudioSequence)
		{
			m_LastRemoteAudioSequence = sequence;
			BeginLocalAudioPreparation(command == 1);
		}
		else if (command == 0 && sequence == m_LastRemoteAudioSequence)
		{
			CancelLocalAudioPreparation();
		}
	}

	private static uint GetSceneNameHash(string sceneName)
	{
		// 端末によって変わるScene.handleではなく、共通のシーン名を比較します。
		uint hash = 2166136261u;
		unchecked
		{
			foreach (char character in sceneName ?? string.Empty) hash = (hash ^ character) * 16777619u;
		}
		return hash;
	}

	private static bool ShouldShowLoading(string sceneName) =>
		!string.Equals(Path.GetFileNameWithoutExtension(sceneName), "ResultScene", StringComparison.OrdinalIgnoreCase);

	private static void BeginLocalAudioPreparation(bool showLoading)
	{
		Scene scene = SceneManager.GetActiveScene();
		if (m_LocalPreparationScene == scene) return;
		m_LocalPreparationScene = scene;
		m_LocalAudioFinished = false;
		var manager = SoundSystem.SoundManager.Instance;
		float seconds = manager != null ? Mathf.Max(manager.SceneExitSeSeconds, manager.SceneExitBgmSeconds) : 0f;
		m_LocalAudioDeadline = Time.realtimeSinceStartupAsDouble + seconds;
		try { MenuButtonSound.PrepareSharedTransition(); }
		catch (Exception exception) { Debug.LogException(exception); }
		SoundSystem.SoundManager.ReportBgmDebug(null, "シーン遷移準備", SoundSystem.SoundManager.EBgmDebugCategory.Waiting);
		m_LocalOverlayShown = showLoading;
		m_LocalOverlayWasVisible = false;
		if (!showLoading) return;

		var overlay = MatchLoadingOverlayController.Instance;
		m_LocalOverlayWasVisible = overlay != null && overlay.IsBlockingOverlayActive;
		try { if (overlay != null) overlay.ShowLoadingImmediate(); }
		catch (Exception exception) { Debug.LogException(exception); }
		try { AudioPreparationChanged?.Invoke(true); }
		catch (Exception exception) { Debug.LogException(exception); }
	}

	private static void FinishLocalAudioPreparation()
	{
		if (!m_LocalPreparationScene.IsValid() || m_LocalAudioFinished) return;
		m_LocalAudioFinished = true;
		try { MenuButtonSound.FinishSharedTransition(); }
		catch (Exception exception) { Debug.LogException(exception); }
		SoundSystem.SoundManager.ReportBgmDebug(null, "端末の遷移音声停止", SoundSystem.SoundManager.EBgmDebugCategory.Waiting);
	}

	private static void CancelLocalAudioPreparation()
	{
		if (!m_LocalPreparationScene.IsValid()) return;
		bool sameScene = m_LocalPreparationScene == SceneManager.GetActiveScene();
		m_LocalPreparationScene = default;
		try { MenuButtonSound.CancelSharedTransition(); }
		catch (Exception exception) { Debug.LogException(exception); }
		if (sameScene && m_LocalOverlayShown)
		{
			try { if (!m_LocalOverlayWasVisible) MatchLoadingOverlayController.Instance?.HideImmediate(); }
			catch (Exception exception) { Debug.LogException(exception); }
			try { AudioPreparationChanged?.Invoke(false); }
			catch (Exception exception) { Debug.LogException(exception); }
		}
	}

	private static void HandleAudioSceneEvent(SceneEvent sceneEvent)
	{
		var network = NetworkManager.Singleton;
		if (sceneEvent == null || network == null) return;
		if (network.IsServer)
		{
			if (sceneEvent.SceneEventType == SceneEventType.LoadEventCompleted) m_AudioLoadInProgress = false;
			return;
		}
		if (sceneEvent.SceneEventType != SceneEventType.Load || sceneEvent.LoadSceneMode != LoadSceneMode.Single) return;
		// 通知が遅れて新シーンが既にアクティブなら、新しい音源を停止しません。
		if (m_LocalPreparationScene.IsValid() && m_LocalPreparationScene != SceneManager.GetActiveScene()) return;
		if (!m_LocalPreparationScene.IsValid() && sceneEvent.SceneName == SceneManager.GetActiveScene().name) return;
		if (!m_LocalPreparationScene.IsValid()) BeginLocalAudioPreparation(ShouldShowLoading(sceneEvent.SceneName));
		// NGOの同期ロードを遅らせず、遅着時も旧音源を持ち越しません。
		FinishLocalAudioPreparation();
		SoundSystem.SoundManager.ReportBgmDebug(null, "クライアント シーンロード開始", SoundSystem.SoundManager.EBgmDebugCategory.Waiting);
	}

	// 音声システムと独立した常駐ドライバーから更新します。
	internal static void UpdateAudioTransition()
	{
		TryBindAudioNetwork();
		var network = NetworkManager.Singleton;
		if (m_AudioLoadInProgress && Time.realtimeSinceStartupAsDouble >= m_AudioLoadGuardDeadline)
			m_AudioLoadInProgress = false;
		if (m_LocalPreparationScene.IsValid() && m_LocalPreparationScene != SceneManager.GetActiveScene())
		{
			m_LocalPreparationScene = default;
		}
		if (m_LocalPreparationScene.IsValid() && !m_LocalAudioFinished &&
			Time.realtimeSinceStartupAsDouble >= m_LocalAudioDeadline)
			FinishLocalAudioPreparation();

		if (m_PendingSceneName == null)
		{
			if (network == null || !network.IsListening)
			{
				m_AudioLoadInProgress = false;
				if (m_LocalPreparationScene.IsValid())
				{
					m_LocalPreparationScene = default;
					try { MenuButtonSound.CancelSharedTransition(); }
					catch (Exception exception) { Debug.LogException(exception); }
				}
			}
			return;
		}

		if (network == null || !network.IsListening || !network.IsServer || network.SceneManager == null ||
			m_PendingSourceScene != SceneManager.GetActiveScene())
		{
			CompletePendingLoad(SceneEventProgressStatus.InternalNetcodeError);
			return;
		}
		if (Time.realtimeSinceStartupAsDouble < m_AudioDeadline) return;

		// 残存音源を止めてから、既存のNGOシーンロードを実行します。
		FinishLocalAudioPreparation();
		string sceneName = m_PendingSceneName;
		SceneEventProgressStatus status;
		try
		{
			m_PendingBeforeLoad?.Invoke();
			SoundSystem.SoundManager.ReportBgmDebug(null, "ホスト シーンロード開始", SoundSystem.SoundManager.EBgmDebugCategory.Waiting);
			m_AudioLoadInProgress = true;
			m_AudioLoadGuardDeadline = Time.realtimeSinceStartupAsDouble +
				Mathf.Max(m_FallbackHeavyTimeoutSeconds, network.NetworkConfig.LoadSceneTimeOut) + 5d;
			status = LoadNetworkSceneNow(sceneName, LoadSceneMode.Single);
		}
		catch (Exception exception)
		{
			Debug.LogException(exception);
			status = SceneEventProgressStatus.InternalNetcodeError;
		}
		CompletePendingLoad(status);
	}

	private static void CompletePendingLoad(SceneEventProgressStatus status)
	{
		var completed = m_PendingCompleted;
		m_PendingSceneName = null;
		m_PendingBeforeLoad = null;
		m_PendingCompleted = null;
		m_PendingSourceScene = default;
		if (status != SceneEventProgressStatus.Started)
		{
			m_AudioLoadInProgress = false;
			SendAudioPreparation(false);
			CancelLocalAudioPreparation();
			Debug.LogWarning($"[NetworkSceneTimeoutController] シーン遷移に失敗しました: {status}");
		}
		completed?.Invoke(status);
	}

	private void Awake()
	{
		if (Instance != null && Instance != this)
		{
			Destroy(gameObject);
			return;
		}

		Instance = this;
		if (transform.parent == null)
		{
			DontDestroyOnLoad(gameObject);
		}
	}

	private void Start()
	{
		EnsureSceneEventSubscribed();
		ApplyLoadSceneTimeout(GetDefaultTimeoutSeconds());
	}

	private void OnDestroy()
	{
		UnsubscribeSceneEvent();

		if (Instance == this)
		{
			Instance = null;
		}
	}

	/// <summary>
	/// 遷移先シーンに応じたタイムアウト時間を設定した上でネットワークシーン遷移を実行します。
	/// インスタンスが未配置の場合でもフォールバック値(通常45秒 / 重量シーン120秒)で安全に動作します。
	/// </summary>
	public static SceneEventProgressStatus LoadNetworkScene(string sceneName, LoadSceneMode loadSceneMode = LoadSceneMode.Single,
		Action<SceneEventProgressStatus> completed = null, Action beforeLoad = null, bool showLoading = true)
	{
		var network = NetworkManager.Singleton;
		if (network == null || network.SceneManager == null)
			return ReportLoadStatus(SceneEventProgressStatus.SceneManagementNotEnabled, completed);
		if (!network.IsServer)
			return ReportLoadStatus(SceneEventProgressStatus.ServerOnlyAction, completed);
		if (m_PendingSceneName != null || m_AudioLoadInProgress)
			return ReportLoadStatus(SceneEventProgressStatus.SceneEventInProgress, completed);
		if (loadSceneMode != LoadSceneMode.Single)
		{
			beforeLoad?.Invoke();
			return ReportLoadStatus(LoadNetworkSceneNow(sceneName, loadSceneMode), completed);
		}
		if (string.IsNullOrEmpty(sceneName) || !Application.CanStreamedLevelBeLoaded(sceneName))
			return ReportLoadStatus(SceneEventProgressStatus.InternalNetcodeError, completed);

		TryBindAudioNetwork();
		m_PendingSceneName = sceneName;
		m_ShowLoadingForTransition = showLoading && ShouldShowLoading(sceneName);
		m_PendingSourceScene = SceneManager.GetActiveScene();
		++m_AudioSequence;
		m_AudioSourceHash = GetSceneNameHash(m_PendingSourceScene.name);
		m_PendingCompleted = completed;
		m_PendingBeforeLoad = beforeLoad;
		var manager = SoundSystem.SoundManager.Instance;
		float seconds = manager != null ? Mathf.Max(manager.SceneExitSeSeconds, manager.SceneExitBgmSeconds) : 0f;
		// 音声の返答は待ちません。通信と出力バッファの余裕を設けた有限時間で進めます。
		double bufferSeconds = 0d;
		try
		{
			AudioSettings.GetDSPBufferSize(out int bufferLength, out int bufferCount);
			if (AudioSettings.outputSampleRate > 0)
				bufferSeconds = (double)bufferLength * bufferCount / AudioSettings.outputSampleRate;
		}
		catch (Exception exception)
		{
			Debug.LogException(exception);
		}
		m_AudioDeadline = Time.realtimeSinceStartupAsDouble + seconds + bufferSeconds + m_AudioNetworkGraceSeconds;
		SendAudioPreparation(true);
		BeginLocalAudioPreparation(m_ShowLoadingForTransition);
		return SceneEventProgressStatus.Started; // ここでは遷移要求の受理。実ロード結果はcompletedへ通知します。
	}

	private static SceneEventProgressStatus ReportLoadStatus(SceneEventProgressStatus status, Action<SceneEventProgressStatus> completed)
	{
		completed?.Invoke(status);
		return status;
	}

	private static SceneEventProgressStatus LoadNetworkSceneNow(string sceneName, LoadSceneMode loadSceneMode)
	{
		return Instance != null ? Instance.LoadSceneInternal(sceneName, loadSceneMode) : LoadSceneWithFallback(sceneName, loadSceneMode);
	}

	private SceneEventProgressStatus LoadSceneInternal(string sceneName, LoadSceneMode loadSceneMode)
	{
		EnsureSceneEventSubscribed();

		int defaultTimeout = GetDefaultTimeoutSeconds();
		int targetTimeout = IsExtendedTimeoutScene(sceneName)
			? GetHeavyTimeoutSeconds()
			: defaultTimeout;

		ApplyLoadSceneTimeout(targetTimeout);

		SceneEventProgressStatus status = NetworkManager.Singleton.SceneManager.LoadScene(sceneName, loadSceneMode);
		if (status != SceneEventProgressStatus.Started)
		{
			ApplyLoadSceneTimeout(defaultTimeout);
		}

		return status;
	}

	private static SceneEventProgressStatus LoadSceneWithFallback(string sceneName, LoadSceneMode loadSceneMode)
	{
		EnsureFallbackSceneEventSubscribed();

		int targetTimeout = MatchesSceneNameList(sceneName, m_FallbackExtendedScenes)
			? m_FallbackHeavyTimeoutSeconds
			: m_FallbackDefaultTimeoutSeconds;

		ApplyLoadSceneTimeout(targetTimeout);

		SceneEventProgressStatus status = NetworkManager.Singleton.SceneManager.LoadScene(sceneName, loadSceneMode);
		if (status != SceneEventProgressStatus.Started)
		{
			ApplyLoadSceneTimeout(m_FallbackDefaultTimeoutSeconds);
		}

		return status;
	}

	private int GetDefaultTimeoutSeconds()
	{
		return m_DefaultLoadSceneTimeoutSeconds > 0
			? m_DefaultLoadSceneTimeoutSeconds
			: m_FallbackDefaultTimeoutSeconds;
	}

	private int GetHeavyTimeoutSeconds()
	{
		int defaultTimeout = GetDefaultTimeoutSeconds();
		int heavyTimeout = m_HeavyLoadSceneTimeoutSeconds > 0
			? m_HeavyLoadSceneTimeoutSeconds
			: m_FallbackHeavyTimeoutSeconds;

		return Mathf.Max(defaultTimeout, heavyTimeout);
	}

	private bool IsExtendedTimeoutScene(string sceneName)
	{
		string[] targetList = (m_ExtendedTimeoutSceneNames != null && m_ExtendedTimeoutSceneNames.Length > 0)
			? m_ExtendedTimeoutSceneNames
			: m_FallbackExtendedScenes;

		return MatchesSceneNameList(sceneName, targetList);
	}

	private static bool MatchesSceneNameList(string sceneName, string[] candidates)
	{
		if (string.IsNullOrWhiteSpace(sceneName) || candidates == null)
		{
			return false;
		}

		string normalizedName = Path.GetFileNameWithoutExtension(sceneName.Trim());
		for (int i = 0; i < candidates.Length; i++)
		{
			string candidate = candidates[i];
			if (string.IsNullOrWhiteSpace(candidate))
			{
				continue;
			}

			string normalizedCandidate = Path.GetFileNameWithoutExtension(candidate.Trim());
			if (string.Equals(normalizedName, normalizedCandidate, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	private static void ApplyLoadSceneTimeout(int timeoutSeconds)
	{
		if (NetworkManager.Singleton == null || NetworkManager.Singleton.NetworkConfig == null)
		{
			return;
		}

		NetworkManager.Singleton.NetworkConfig.LoadSceneTimeOut = Mathf.Max(1, timeoutSeconds);
	}

	private void EnsureSceneEventSubscribed()
	{
		if (NetworkManager.Singleton == null || NetworkManager.Singleton.SceneManager == null)
		{
			return;
		}

		NetworkSceneManager current = NetworkManager.Singleton.SceneManager;
		if (m_SubscribedSceneManager == current)
		{
			return;
		}

		UnsubscribeSceneEvent();
		m_SubscribedSceneManager = current;
		m_SubscribedSceneManager.OnLoadEventCompleted += HandleLoadEventCompleted;
	}

	private void UnsubscribeSceneEvent()
	{
		if (m_SubscribedSceneManager != null)
		{
			m_SubscribedSceneManager.OnLoadEventCompleted -= HandleLoadEventCompleted;
			m_SubscribedSceneManager = null;
		}
	}

	private void HandleLoadEventCompleted(
		string sceneName,
		LoadSceneMode loadSceneMode,
		List<ulong> clientsCompleted,
		List<ulong> clientsTimedOut)
	{
		ApplyLoadSceneTimeout(GetDefaultTimeoutSeconds());
	}

	private static void EnsureFallbackSceneEventSubscribed()
	{
		if (NetworkManager.Singleton == null || NetworkManager.Singleton.SceneManager == null)
		{
			return;
		}

		NetworkSceneManager current = NetworkManager.Singleton.SceneManager;
		if (m_FallbackSubscribedSceneManager == current)
		{
			return;
		}

		if (m_FallbackSubscribedSceneManager != null)
		{
			m_FallbackSubscribedSceneManager.OnLoadEventCompleted -= HandleFallbackLoadEventCompleted;
		}

		m_FallbackSubscribedSceneManager = current;
		m_FallbackSubscribedSceneManager.OnLoadEventCompleted += HandleFallbackLoadEventCompleted;
	}

	private static void HandleFallbackLoadEventCompleted(
		string sceneName,
		LoadSceneMode loadSceneMode,
		List<ulong> clientsCompleted,
		List<ulong> clientsTimedOut)
	{
		ApplyLoadSceneTimeout(m_FallbackDefaultTimeoutSeconds);
	}
}
