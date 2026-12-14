using Unity.Netcode;

/// <summary>
/// 観戦カメラの実況システムで検知・再生するイベント種別。
/// </summary>
public enum ECommentaryEventType : byte
{
	None = 0,
	MatchStart = 1,
	TimeRemaining60 = 2,
	TimeRemaining30 = 3,
	TimeRemaining10 = 4,
	MatchFinishWin = 5,
	MatchFinishDraw = 6,
	GoalFirst = 10,
	GoalEqualizer = 11,
	GoalComeback = 12,
	GoalAssisted = 13,
	GoalLongShot = 14,
	GoalNormal = 15,
	GoalReplayStart = 16,
	PassChain = 20,
	PassCut = 21,
	GoalSave = 22,
	BallSteal = 23,
	GoalChance = 25,
	BreakawayAttack = 26,
	AmbientLead = 30,
	AmbientTied = 31,
	AmbientFreeBall = 32,
}

/// <summary>
/// サーバー側でゴール確定時に発行される詳細コンテキスト。
/// </summary>
public readonly struct GoalScoredDetail
{
	public readonly ETeamType m_ScoringTeam;
	public readonly int m_RedScoreBefore;
	public readonly int m_BlueScoreBefore;
	public readonly int m_RedScoreAfter;
	public readonly int m_BlueScoreAfter;
	public readonly bool m_HasAssist;
	public readonly int m_PassChainCount;
	public readonly float m_ShotDistance;
	public readonly float m_RemainingTimeSeconds;

	public GoalScoredDetail(
		ETeamType scoringTeam,
		int redScoreBefore,
		int blueScoreBefore,
		int redScoreAfter,
		int blueScoreAfter,
		bool hasAssist,
		int passChainCount,
		float shotDistance,
		float remainingTimeSeconds)
	{
		m_ScoringTeam = scoringTeam;
		m_RedScoreBefore = redScoreBefore;
		m_BlueScoreBefore = blueScoreBefore;
		m_RedScoreAfter = redScoreAfter;
		m_BlueScoreAfter = blueScoreAfter;
		m_HasAssist = hasAssist;
		m_PassChainCount = passChainCount;
		m_ShotDistance = shotDistance;
		m_RemainingTimeSeconds = remainingTimeSeconds;
	}
}

/// <summary>
/// サーバーから全端末の観戦システムへ同期する実況イベントペイロード。
/// </summary>
public struct SpectatorCommentaryMessage : INetworkSerializable
{
	public ECommentaryEventType m_EventType;
	public ETeamType m_Team;
	public int m_PrimaryValue;
	public int m_RedScore;
	public int m_BlueScore;
	public ushort m_VariantSeed;

	public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
	{
		byte eventByte = (byte)m_EventType;
		serializer.SerializeValue(ref eventByte);
		if (serializer.IsReader)
		{
			m_EventType = (ECommentaryEventType)eventByte;
		}

		byte teamByte = (byte)m_Team;
		serializer.SerializeValue(ref teamByte);
		if (serializer.IsReader)
		{
			m_Team = (ETeamType)teamByte;
		}

		serializer.SerializeValue(ref m_PrimaryValue);
		serializer.SerializeValue(ref m_RedScore);
		serializer.SerializeValue(ref m_BlueScore);
		serializer.SerializeValue(ref m_VariantSeed);
	}
}
