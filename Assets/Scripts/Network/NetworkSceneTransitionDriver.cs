using System;
using SoundSystem;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>各端末の遷移音を終了させます。シーン同期・ロード画面・試合開始は既存処理に任せます。</summary>
internal sealed class NetworkSceneTransitionDriver : MonoBehaviour
{
	private const string m_PreparationMessage = "MS.SceneAudioPreparation.v7";
	private const double m_RemotePreparationTimeoutSeconds = 15d;
	private const double m_RemoteLoadRecoveryMinimumSeconds = 125d;
	private static NetworkSceneTransitionDriver m_Instance;
	private CustomMessagingManager m_Messaging;
	private NetworkSceneManager m_SceneManager;
	private NetworkManager m_Network;
	private Scene m_LocalScene;
	private bool m_AudioFinished;
	private double m_LocalDeadline;
	private double m_RemoteRecoveryDeadline;
	private uint m_Sequence;
	private uint m_LastRemoteSequence;
	private uint m_SourceHash;
	private Func<SceneEventProgressStatus> m_PendingLoad;
	private NetworkManager m_PendingNetwork;
	private Action<SceneEventProgressStatus> m_Completed;
	private double m_HostDeadline;

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	private static void Register()
	{
		var root = new GameObject(nameof(NetworkSceneTransitionDriver));
		DontDestroyOnLoad(root);
		m_Instance = root.AddComponent<NetworkSceneTransitionDriver>();
	}

	internal static SceneEventProgressStatus Request(Func<SceneEventProgressStatus> load, Action<SceneEventProgressStatus> completed)
	{
		if (m_Instance == null)
		{
			var status = load();
			completed?.Invoke(status);
			return status;
		}
		return m_Instance.BeginHost(load, completed);
	}

	private SceneEventProgressStatus BeginHost(Func<SceneEventProgressStatus> load, Action<SceneEventProgressStatus> completed)
	{
		TryBindNetwork();
		if (m_PendingLoad != null || (m_LocalScene.IsValid() && m_LocalScene == SceneManager.GetActiveScene()))
		{
			completed?.Invoke(SceneEventProgressStatus.SceneEventInProgress);
			return SceneEventProgressStatus.SceneEventInProgress;
		}

		m_LocalScene = default;
		m_PendingLoad = load;
		m_PendingNetwork = NetworkManager.Singleton;
		m_Completed = completed;
		++m_Sequence;
		m_SourceHash = HashScene(SceneManager.GetActiveScene().name);
		TrySendPreparation(true);
		var manager = SoundManager.Instance;
		bool hadAudio = manager != null && manager.HasActiveTransitionAudio;
		BeginLocal();
		// 出力バッファの余裕はホスト自身の音声にだけ適用します。通信待機は追加しません。
		double buffer = 0d;
		if (hadAudio && !AudioListener.pause)
		{
			AudioSettings.GetDSPBufferSize(out int length, out int count);
			if (AudioSettings.outputSampleRate > 0)
			{
				buffer = (double)length * count / AudioSettings.outputSampleRate;
			}
		}
		m_HostDeadline = m_LocalDeadline + buffer;
		return SceneEventProgressStatus.Started;
	}

	private void Update()
	{
		TryBindNetwork();
		if (m_LocalScene.IsValid() && m_LocalScene != SceneManager.GetActiveScene())
		{
			m_LocalScene = default;
			m_RemoteRecoveryDeadline = 0d;
		}
		if (m_PendingLoad != null && (m_PendingNetwork != NetworkManager.Singleton || m_PendingNetwork == null || !m_PendingNetwork.IsListening || !m_PendingNetwork.IsServer ||
			!m_LocalScene.IsValid()))
		{
			Complete(SceneEventProgressStatus.InternalNetcodeError);
			return;
		}
		if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening)
		{
			CancelLocal();
			return;
		}
		// クライアントの音声抑制だけを解除します。シーン同期やホストのロード開始条件には影響させません。
		if (!NetworkManager.Singleton.IsServer && m_RemoteRecoveryDeadline > 0d &&
			Time.realtimeSinceStartupAsDouble >= m_RemoteRecoveryDeadline)
		{
			CancelLocal();
			Debug.LogWarning("[NetworkSceneTransitionDriver] 遷移音声の抑制をタイムアウトで解除しました。");
			SoundManager.ReportBgmDebug(null, "遷移音声抑制タイムアウト解除", SoundManager.EBgmDebugCategory.Waiting);
			return;
		}
		if (m_LocalScene.IsValid() && !m_AudioFinished && Time.realtimeSinceStartupAsDouble >= m_LocalDeadline)
		{
			FinishLocal();
		}
		if (m_PendingLoad == null || Time.realtimeSinceStartupAsDouble < m_HostDeadline)
		{
			return;
		}

		FinishLocal();
		SceneEventProgressStatus status;
		try
		{
			SoundManager.ReportBgmDebug(null, "ホスト シーンロード開始", SoundManager.EBgmDebugCategory.Waiting);
			status = m_PendingLoad();
		}
		catch (Exception exception)
		{
			Debug.LogException(exception);
			status = SceneEventProgressStatus.InternalNetcodeError;
		}
		Complete(status);
	}

	private void Complete(SceneEventProgressStatus status)
	{
		var completed = m_Completed;
		m_PendingLoad = null;
		m_PendingNetwork = null;
		m_Completed = null;
		if (status != SceneEventProgressStatus.Started)
		{
			TrySendPreparation(false);
			CancelLocal();
			Debug.LogWarning($"[NetworkSceneTransitionDriver] シーン遷移に失敗しました: {status}");
		}
		completed?.Invoke(status);
	}

	private void TryBindNetwork()
	{
		try
		{
			BindNetwork();
		}
		catch (Exception exception)
		{
			Debug.LogException(exception);
		}
	}

	private void BindNetwork()
	{
		var network = NetworkManager.Singleton;
		var messaging = network != null && network.IsListening ? network.CustomMessagingManager : null;
		var sceneManager = network != null && network.IsListening ? network.SceneManager : null;
		if (m_Network != network || m_Messaging != messaging)
		{
			// 接続先が変わった場合に旧接続の音声抑制を持ち越しません。
			if (m_RemoteRecoveryDeadline > 0d)
			{
				CancelLocal();
			}
			m_Messaging?.UnregisterNamedMessageHandler(m_PreparationMessage);
			m_Network = network;
			m_Messaging = messaging;
			m_LastRemoteSequence = 0;
			m_Messaging?.RegisterNamedMessageHandler(m_PreparationMessage, ReceivePreparation);
		}
		if (m_SceneManager != sceneManager)
		{
			if (m_SceneManager != null) m_SceneManager.OnSceneEvent -= HandleSceneEvent;
			m_SceneManager = sceneManager;
			if (m_SceneManager != null) m_SceneManager.OnSceneEvent += HandleSceneEvent;
		}
	}

	private void TrySendPreparation(bool prepare)
	{
		try
		{
			SendPreparation(prepare);
		}
		catch (Exception exception)
		{
			Debug.LogException(exception);
		}
	}

	private void SendPreparation(bool prepare)
	{
		if (m_Network == null || !m_Network.IsServer || m_Messaging == null)
		{
			return;
		}
		using (var writer = new FastBufferWriter(sizeof(byte) + sizeof(uint) * 2, Allocator.Temp))
		{
			writer.WriteValueSafe((byte)(prepare ? 1 : 0));
			writer.WriteValueSafe(m_Sequence);
			writer.WriteValueSafe(m_SourceHash);
			foreach (ulong id in m_Network.ConnectedClientsIds)
			{
				if (id == NetworkManager.ServerClientId) continue;
				try
				{
					m_Messaging.SendNamedMessage(m_PreparationMessage, id, writer, NetworkDelivery.ReliableSequenced);
				}
				catch (Exception exception)
				{
					Debug.LogException(exception);
				}
			}
		}
	}

	private void ReceivePreparation(ulong sender, FastBufferReader reader)
	{
		if (m_Network == null || m_Network.IsServer || sender != NetworkManager.ServerClientId ||
			!reader.TryBeginRead(sizeof(byte) + sizeof(uint) * 2))
		{
			return;
		}
		reader.ReadValueSafe(out byte command);
		reader.ReadValueSafe(out uint sequence);
		reader.ReadValueSafe(out uint sourceHash);
		if (sourceHash != HashScene(SceneManager.GetActiveScene().name)) return;
		if (command == 1 && sequence > m_LastRemoteSequence)
		{
			m_LastRemoteSequence = sequence;
			BeginLocal();
			m_RemoteRecoveryDeadline = Math.Max(m_RemoteRecoveryDeadline, m_LocalDeadline + m_RemotePreparationTimeoutSeconds);
		}
		else if (command == 0 && sequence == m_LastRemoteSequence)
		{
			CancelLocal();
		}
	}

	private void HandleSceneEvent(SceneEvent sceneEvent)
	{
		if (m_Network == null || m_Network.IsServer || sceneEvent == null ||
			sceneEvent.SceneEventType != SceneEventType.Load || sceneEvent.LoadSceneMode != LoadSceneMode.Single)
		{
			return;
		}
		if (sceneEvent.SceneName == SceneManager.GetActiveScene().name) return;
		// 通知が遅れた場合でも、NGOのロードを待たせずに旧音源を停止します。
		BeginLocal();
		FinishLocal();
		// 正常な重量シーンのロード中には音声を復帰させないよう、ロード開始後は期限を延長します。
		double recoverySeconds = Math.Max(m_RemoteLoadRecoveryMinimumSeconds, m_Network.NetworkConfig.LoadSceneTimeOut + 5d);
		m_RemoteRecoveryDeadline = Time.realtimeSinceStartupAsDouble + recoverySeconds;
		SoundManager.ReportBgmDebug(null, "クライアント シーンロード開始", SoundManager.EBgmDebugCategory.Waiting);
	}

	private void BeginLocal()
	{
		Scene scene = SceneManager.GetActiveScene();
		if (m_LocalScene == scene) return;
		m_LocalScene = scene;
		m_AudioFinished = false;
		double seconds = 0d;
		try
		{
			seconds = MenuButtonSound.PrepareSharedTransition();
		}
		catch (Exception exception)
		{
			Debug.LogException(exception);
		}
		m_LocalDeadline = Time.realtimeSinceStartupAsDouble + seconds;
		SoundManager.ReportBgmDebug(null, "シーン遷移音声準備", SoundManager.EBgmDebugCategory.Waiting);
	}

	private void FinishLocal()
	{
		if (!m_LocalScene.IsValid() || m_LocalScene != SceneManager.GetActiveScene() || m_AudioFinished)
		{
			return;
		}
		m_AudioFinished = true;
		try
		{
			MenuButtonSound.FinishSharedTransition();
		}
		catch (Exception exception)
		{
			Debug.LogException(exception);
		}
		SoundManager.ReportBgmDebug(null, "端末の遷移音声停止", SoundManager.EBgmDebugCategory.Waiting);
	}

	private void CancelLocal()
	{
		m_RemoteRecoveryDeadline = 0d;
		if (!m_LocalScene.IsValid()) return;
		if (m_LocalScene == SceneManager.GetActiveScene())
		{
			try
			{
				MenuButtonSound.CancelSharedTransition();
			}
			catch (Exception exception)
			{
				Debug.LogException(exception);
			}
		}
		m_LocalScene = default;
	}

	private static uint HashScene(string sceneName)
	{
		uint hash = 2166136261u;
		unchecked
		{
			foreach (char character in sceneName ?? string.Empty) hash = (hash ^ character) * 16777619u;
		}
		return hash;
	}

	private void OnDestroy()
	{
		if (m_RemoteRecoveryDeadline > 0d)
		{
			CancelLocal();
		}
		m_Messaging?.UnregisterNamedMessageHandler(m_PreparationMessage);
		if (m_SceneManager != null) m_SceneManager.OnSceneEvent -= HandleSceneEvent;
		if (m_Instance == this) m_Instance = null;
	}
}
