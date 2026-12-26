using System;
using System.Collections.Generic;
using Unity.Netcode;

/// <summary>
/// 個人別チュートリアルの進行状態です。
/// </summary>
internal enum ETutorialPlayerPhase : byte
{
	PreparingStep,
	ActiveStep,
	PreparingPractice,
	FreePractice,
	StepCleared,
}

/// <summary>
/// サーバー時刻を基準とした課題達成演出の有効区間です。
/// </summary>
internal struct TutorialStepClearTiming : INetworkSerializable, IEquatable<TutorialStepClearTiming>
{
	private double m_StartedAt;
	private double m_EndsAt;

	public double EndsAt => m_EndsAt;
	public bool IsActive => m_EndsAt > m_StartedAt;

	public TutorialStepClearTiming(double startedAt, float duration)
	{
		m_StartedAt = startedAt;
		m_EndsAt = startedAt + duration;
	}

	public float GetRemainingRatio(double serverTime)
	{
		if (!IsActive) return 0f;
		return (float)Math.Max(0d, Math.Min(1d, (m_EndsAt - serverTime) / (m_EndsAt - m_StartedAt)));
	}

	public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
	{
		serializer.SerializeValue(ref m_StartedAt);
		serializer.SerializeValue(ref m_EndsAt);
	}

	public bool Equals(TutorialStepClearTiming other) =>
		m_StartedAt.Equals(other.m_StartedAt) && m_EndsAt.Equals(other.m_EndsAt);

	public override bool Equals(object obj) => obj is TutorialStepClearTiming other && Equals(other);
	public override int GetHashCode() => HashCode.Combine(m_StartedAt, m_EndsAt);
}

internal struct TutorialPlayerProgress : INetworkSerializable, IEquatable<TutorialPlayerProgress>
{
	private ulong m_ClientId;
	private int m_StepIndex;
	private ETutorialPlayerPhase m_Phase;
	private TutorialStepClearTiming m_ClearTiming;

	public ulong ClientId => m_ClientId;
	public int StepIndex => m_StepIndex;
	public ETutorialPlayerPhase Phase => m_Phase;
	public TutorialStepClearTiming ClearTiming => m_ClearTiming;
	public bool IsCompleted => m_Phase == ETutorialPlayerPhase.PreparingPractice ||
		m_Phase == ETutorialPlayerPhase.FreePractice;

	public TutorialPlayerProgress(ulong clientId, int stepIndex, ETutorialPlayerPhase phase,
		TutorialStepClearTiming clearTiming = default)
	{
		m_ClientId = clientId;
		m_StepIndex = stepIndex;
		m_Phase = phase;
		m_ClearTiming = clearTiming;
	}

	public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
	{
		serializer.SerializeValue(ref m_ClientId);
		serializer.SerializeValue(ref m_StepIndex);
		byte phase = (byte)m_Phase;
		serializer.SerializeValue(ref phase);
		serializer.SerializeValue(ref m_ClearTiming);
		if (serializer.IsReader)
		{
			m_Phase = (ETutorialPlayerPhase)phase;
		}
	}

	public bool Equals(TutorialPlayerProgress other)
	{
		return m_ClientId == other.m_ClientId && m_StepIndex == other.m_StepIndex &&
			m_Phase == other.m_Phase && m_ClearTiming.Equals(other.m_ClearTiming);
	}

	public override bool Equals(object obj) => obj is TutorialPlayerProgress other && Equals(other);
	public override int GetHashCode() => HashCode.Combine(m_ClientId, m_StepIndex, m_Phase, m_ClearTiming);
}

/// <summary>
/// 試合開始前のチュートリアル参加者と個人別完了状態を管理します。
/// 同期およびフェーズ遷移はMatchManagerが担当します。
/// </summary>
internal sealed class TutorialManager
{
	private static string m_QueuedSceneName;
	private static bool m_QueuedTutorialEnabled;

	private readonly NetworkList<TutorialPlayerProgress> m_Players;

	public TutorialManager(NetworkList<TutorialPlayerProgress> players)
	{
		m_Players = players;
	}

	public bool AreAllParticipantsReadyForFirstStep => AreAllParticipantsInPhase(ETutorialPlayerPhase.ActiveStep);
	public bool AreAllParticipantsReadyForMatch => AreAllParticipantsInPhase(ETutorialPlayerPhase.FreePractice);

	private bool AreAllParticipantsInPhase(ETutorialPlayerPhase phase)
	{
		if (m_Players.Count == 0) return false;
		for (int i = 0; i < m_Players.Count; i++)
		{
			if (m_Players[i].Phase != phase) return false;
		}
		return true;
	}

	public static int FindPlayerIndex(NetworkList<TutorialPlayerProgress> players, ulong clientId)
	{
		for (int i = 0; i < players.Count; i++)
		{
			if (players[i].ClientId == clientId) return i;
		}
		return -1;
	}

	public void SetProgress(int listIndex, int stepIndex, ETutorialPlayerPhase phase,
		TutorialStepClearTiming clearTiming = default)
	{
		TutorialPlayerProgress previous = m_Players[listIndex];
		m_Players[listIndex] = new TutorialPlayerProgress(previous.ClientId, stepIndex, phase, clearTiming);
	}

	/// <summary>
	/// ロビーで確定した今回の設定を、次のMatchManagerの初期化にだけ引き継ぎます。
	/// 呼び出しはサーバー側に限定します。
	/// </summary>
	public static void QueueNextMatch(string sceneName, bool tutorialEnabled)
	{
		m_QueuedSceneName = sceneName;
		m_QueuedTutorialEnabled = tutorialEnabled;
	}

	public static bool ConsumeQueuedTutorial(string sceneName)
	{
		bool enabled = m_QueuedSceneName == sceneName && m_QueuedTutorialEnabled;
		ClearQueuedMatch();
		return enabled;
	}

	public static void ClearQueuedMatch()
	{
		m_QueuedSceneName = null;
		m_QueuedTutorialEnabled = false;
	}

	/// <summary>
	/// ロビーの表示端末数ではなく、実際に操作キャラが生成された参加者を登録します。
	/// 観戦者や観戦専用ホストはPlayerObjectを持たないため対象外です。
	/// </summary>
	public void Begin(NetworkManager networkManager)
	{
		Clear();
		foreach (NetworkClient client in networkManager.ConnectedClientsList)
		{
			if (IsPlayingClient(client))
			{
				m_Players.Add(new TutorialPlayerProgress(client.ClientId, 0, ETutorialPlayerPhase.PreparingStep));
			}
		}
	}

	public static bool ArePlayingClientsSceneReady(NetworkManager networkManager, HashSet<ulong> sceneReadyClients)
	{
		foreach (NetworkClient client in networkManager.ConnectedClientsList)
		{
			if (IsPlayingClient(client) && !sceneReadyClients.Contains(client.ClientId))
			{
				return false;
			}
		}
		return true;
	}

	private static bool IsPlayingClient(NetworkClient client)
	{
		NetworkObject playerObject = client.PlayerObject;
		return playerObject != null && playerObject.IsSpawned &&
			playerObject.TryGetComponent<PlayerController>(out _);
	}

	public void RemoveParticipant(ulong clientId)
	{
		int index = FindPlayerIndex(m_Players, clientId);
		if (index >= 0)
		{
			m_Players.RemoveAt(index);
		}
	}

	public void Clear()
	{
		if (m_Players.Count > 0)
		{
			m_Players.Clear();
		}
	}
}
