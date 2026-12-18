using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// サーバー側で試合進行・ボール・電撃などのゲーム内状況を検知し、
/// 観戦カメラ向けの実況イベントをMatchManager経由で全端末へ配信する中継コンポーネント。
/// </summary>
public sealed class SpectatorCommentaryRelay : MonoBehaviour
{
	private const float m_DefaultGoalChanceDistance = 24.0f;
	private const float m_DefaultGoalSaveDistance = 24.0f;
	private const float m_DefaultLongShotDistance = 35.0f;
	private const int m_DefaultPassChainThreshold = 2;
	private const float m_DefaultAmbientIntervalSeconds = 14.0f;
	private const float m_DefaultGoalChanceCooldownSeconds = 7.0f;
	private const float m_DefaultGoalChanceStaySeconds = 0.35f;
	private const float m_DefaultBreakawayCooldownSeconds = 8.0f;
	private const float m_DefaultBreakawayStaySeconds = 0.4f;

	[Header("検知しきい値設定(0以下で既定値を使用)")]
	[Tooltip("ゴール前チャンスとみなすボールとゴールの距離(m、0以下で既定値24m)")]
	[SerializeField] private float m_GoalChanceDistance;
	[Tooltip("相手シュートカットをセーブとみなす自陣ゴールからの距離(m、0以下で既定値24m)")]
	[SerializeField] private float m_GoalSaveDistance;
	[Tooltip("ロングシュートゴールとみなすシュート距離(m、0以下で既定値35m)")]
	[SerializeField] private float m_LongShotDistance;
	[Tooltip("連続パス実況を発生させる最小パス回数(0以下で既定値2回)")]
	[SerializeField] private int m_PassChainThreshold;
	[Tooltip("イベントが発生しない間に戦況つなぎ実況を出す間隔(秒、0以下で既定値14秒)")]
	[SerializeField] private float m_AmbientIntervalSeconds;
	[Tooltip("ゴール前チャンス実況の最小再発間隔(秒、0以下で既定値7秒)")]
	[SerializeField] private float m_GoalChanceCooldownSeconds;
	[Tooltip("抜け出し攻撃とみなす条件の連続維持時間(秒、0以下で既定値0.4秒)")]
	[SerializeField] private float m_BreakawayStaySeconds;
	[Tooltip("抜け出し攻撃実況の最小再発間隔(秒、0以下で既定値8秒)")]
	[SerializeField] private float m_BreakawayCooldownSeconds;

	private readonly Dictionary<ulong, ETeamType> m_ClientTeamCache = new Dictionary<ulong, ETeamType>(8);
	private readonly Dictionary<ulong, PlayerNetworkProfile> m_PlayerProfileCache = new Dictionary<ulong, PlayerNetworkProfile>(8);

	private MatchManager m_SubscribedMatchManager;
	private BallController m_SubscribedBall;
	private GoalController[] m_CachedGoals;
	private Vector3 m_RedScoringGoalPos;
	private Vector3 m_BlueScoringGoalPos;
	private bool m_HasGoalPositions;
	private bool m_HasRedScoringGoal;
	private bool m_HasBlueScoringGoal;

	private bool m_HasStartedMatchCommentary;
	private bool m_HasSent60Seconds;
	private bool m_HasSent30Seconds;
	private bool m_HasSent10Seconds;
	private int m_PreviousRemainingSeconds = -1;
	private int m_InitialMatchDuration;
	private float m_LastBroadcastTime;
	private float m_LastGoalChanceTime;
	private float m_GoalChanceStayTimer;
	private ETeamType m_PendingGoalChanceTeam;
	private float m_LastBreakawayTime = -999f;
	private float m_BreakawayStayTimer;
	private ulong m_PendingBreakawayClientId;

	private void OnEnable()
	{
		TryEnsureSubscriptions();
	}

	private void OnDisable()
	{
		UnsubscribeMatchManager();
		UnsubscribeBall();
		m_PlayerProfileCache.Clear();
	}

	private void Update()
	{
		if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
		{
			return;
		}

		TryEnsureSubscriptions();
		EnsureGoalPositions();

		if (m_SubscribedMatchManager == null || !m_SubscribedMatchManager.IsSpawned)
		{
			return;
		}

		if (m_SubscribedMatchManager.MatchState != MatchManager.EMatchState.Playing)
		{
			m_GoalChanceStayTimer = 0f;
			m_PendingGoalChanceTeam = ETeamType.None;
			ResetBreakawayTracker();
			return;
		}

		EvaluateGoalChance();
		EvaluateBreakawayAttack();
		EvaluateAmbientCommentary();
	}

	private void TryEnsureSubscriptions()
	{
		if (m_SubscribedMatchManager == null && MatchManager.Instance != null)
		{
			m_SubscribedMatchManager = MatchManager.Instance;
			m_SubscribedMatchManager.MatchStateChanged += HandleMatchStateChanged;
			m_SubscribedMatchManager.RemainingTimeChanged += HandleRemainingTimeChanged;
			m_SubscribedMatchManager.GoalScoredDetailedServer += HandleGoalScoredDetailedServer;
		}

		if (m_SubscribedBall == null)
		{
			BallController ball = FindFirstObjectByType<BallController>();
			if (ball != null)
			{
				m_SubscribedBall = ball;
				m_SubscribedBall.FriendlyPassCompleted += HandleFriendlyPassCompleted;
				m_SubscribedBall.EnemyShotIntercepted += HandleEnemyShotIntercepted;
				m_SubscribedBall.BallStealStartedFromEnemy += HandleBallStealStartedFromEnemy;
			}
		}
	}

	private void UnsubscribeMatchManager()
	{
		if (m_SubscribedMatchManager == null)
		{
			return;
		}

		m_SubscribedMatchManager.MatchStateChanged -= HandleMatchStateChanged;
		m_SubscribedMatchManager.RemainingTimeChanged -= HandleRemainingTimeChanged;
		m_SubscribedMatchManager.GoalScoredDetailedServer -= HandleGoalScoredDetailedServer;
		m_SubscribedMatchManager = null;
	}

	private void UnsubscribeBall()
	{
		if (m_SubscribedBall == null)
		{
			return;
		}

		m_SubscribedBall.FriendlyPassCompleted -= HandleFriendlyPassCompleted;
		m_SubscribedBall.EnemyShotIntercepted -= HandleEnemyShotIntercepted;
		m_SubscribedBall.BallStealStartedFromEnemy -= HandleBallStealStartedFromEnemy;
		m_SubscribedBall = null;
	}

	private void EnsureGoalPositions()
	{
		if (m_HasGoalPositions)
		{
			return;
		}

		m_CachedGoals = FindObjectsByType<GoalController>(FindObjectsSortMode.None);
		if (m_CachedGoals == null || m_CachedGoals.Length == 0)
		{
			return;
		}

		bool hasRed = false;
		bool hasBlue = false;
		for (int i = 0; i < m_CachedGoals.Length; i++)
		{
			GoalController goal = m_CachedGoals[i];
			if (goal == null)
			{
				continue;
			}

			if (goal.ScoringTeam == ETeamType.Red)
			{
				m_RedScoringGoalPos = goal.transform.position;
				hasRed = true;
			}
			else if (goal.ScoringTeam == ETeamType.Blue)
			{
				m_BlueScoringGoalPos = goal.transform.position;
				hasBlue = true;
			}
		}

		m_HasRedScoringGoal = hasRed;
		m_HasBlueScoringGoal = hasBlue;
		m_HasGoalPositions = hasRed || hasBlue;
	}

	private void HandleMatchStateChanged(MatchManager.EMatchState newState)
	{
		if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
		{
			return;
		}

		switch (newState)
		{
			case MatchManager.EMatchState.Waiting:
				ResetMatchStateTrackers();
				break;

			case MatchManager.EMatchState.Playing:
				if (!m_HasStartedMatchCommentary)
				{
					m_HasStartedMatchCommentary = true;
					m_InitialMatchDuration = m_SubscribedMatchManager != null ? m_SubscribedMatchManager.RemainingTimeSeconds : 0;
					m_PreviousRemainingSeconds = m_InitialMatchDuration;
					Broadcast(ECommentaryEventType.MatchStart, ETeamType.Red, 0);
				}
				break;

			case MatchManager.EMatchState.GoalReplay:
				Broadcast(ECommentaryEventType.GoalReplayStart, m_SubscribedMatchManager != null ? m_SubscribedMatchManager.GoalScoringTeam : ETeamType.None, 0);
				break;

			case MatchManager.EMatchState.Finished:
				if (m_SubscribedMatchManager != null)
				{
					ETeamType winner = m_SubscribedMatchManager.WinnerTeam;
					ECommentaryEventType finishEvent = winner == ETeamType.None
						? ECommentaryEventType.MatchFinishDraw
						: ECommentaryEventType.MatchFinishWin;
					Broadcast(finishEvent, winner, 0);
				}
				break;
		}
	}

	private void HandleRemainingTimeChanged(int remainingSeconds)
	{
		if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer || m_SubscribedMatchManager == null)
		{
			return;
		}

		if (m_SubscribedMatchManager.IsInfiniteTimeEnabled || m_SubscribedMatchManager.MatchState != MatchManager.EMatchState.Playing)
		{
			return;
		}

		if (m_PreviousRemainingSeconds < 0)
		{
			m_PreviousRemainingSeconds = remainingSeconds;
			return;
		}

		if (!m_HasSent60Seconds && m_InitialMatchDuration > 70 && m_PreviousRemainingSeconds > 60 && remainingSeconds <= 60)
		{
			m_HasSent60Seconds = true;
			Broadcast(ECommentaryEventType.TimeRemaining60, ETeamType.None, remainingSeconds);
		}
		else if (!m_HasSent30Seconds && m_InitialMatchDuration > 35 && m_PreviousRemainingSeconds > 30 && remainingSeconds <= 30)
		{
			m_HasSent30Seconds = true;
			Broadcast(ECommentaryEventType.TimeRemaining30, ETeamType.None, remainingSeconds);
		}
		else if (!m_HasSent10Seconds && m_InitialMatchDuration > 15 && m_PreviousRemainingSeconds > 10 && remainingSeconds <= 10 && remainingSeconds > 0)
		{
			m_HasSent10Seconds = true;
			Broadcast(ECommentaryEventType.TimeRemaining10, ETeamType.None, remainingSeconds);
		}

		m_PreviousRemainingSeconds = remainingSeconds;
	}

	private void HandleGoalScoredDetailedServer(GoalScoredDetail detail)
	{
		if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
		{
			return;
		}

		ECommentaryEventType eventType = DetermineGoalEventType(in detail, out int primaryValue);
		Broadcast(eventType, detail.m_ScoringTeam, primaryValue, detail.m_RedScoreAfter, detail.m_BlueScoreAfter);
	}

	private ECommentaryEventType DetermineGoalEventType(in GoalScoredDetail detail, out int primaryValue)
	{
		primaryValue = 0;
		if (detail.m_RedScoreBefore == 0 && detail.m_BlueScoreBefore == 0)
		{
			return ECommentaryEventType.GoalFirst;
		}

		bool wasTrailing = (detail.m_ScoringTeam == ETeamType.Red && detail.m_RedScoreBefore < detail.m_BlueScoreBefore) ||
			(detail.m_ScoringTeam == ETeamType.Blue && detail.m_BlueScoreBefore < detail.m_RedScoreBefore);
		bool isLeadingAfter = (detail.m_ScoringTeam == ETeamType.Red && detail.m_RedScoreAfter > detail.m_BlueScoreAfter) ||
			(detail.m_ScoringTeam == ETeamType.Blue && detail.m_BlueScoreAfter > detail.m_RedScoreAfter);

		if (wasTrailing && isLeadingAfter)
		{
			return ECommentaryEventType.GoalComeback;
		}

		if (detail.m_RedScoreAfter == detail.m_BlueScoreAfter)
		{
			return ECommentaryEventType.GoalEqualizer;
		}

		float longShotThreshold = m_LongShotDistance > 0.1f ? m_LongShotDistance : m_DefaultLongShotDistance;
		if (detail.m_ShotDistance >= longShotThreshold)
		{
			primaryValue = Mathf.RoundToInt(detail.m_ShotDistance);
			return ECommentaryEventType.GoalLongShot;
		}

		if (detail.m_HasAssist)
		{
			return ECommentaryEventType.GoalAssisted;
		}

		return ECommentaryEventType.GoalNormal;
	}

	private void HandleFriendlyPassCompleted(ulong passerClientId, ulong receiverClientId, float distance)
	{
		if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer || m_SubscribedBall == null)
		{
			return;
		}

		if (m_SubscribedMatchManager == null || m_SubscribedMatchManager.MatchState != MatchManager.EMatchState.Playing)
		{
			return;
		}

		int passThreshold = m_PassChainThreshold > 0 ? m_PassChainThreshold : m_DefaultPassChainThreshold;
		int chainCount = m_SubscribedBall.CurrentPassChainCount;
		if (chainCount < passThreshold)
		{
			return;
		}

		ETeamType team = ResolveClientTeam(receiverClientId);
		if (team == ETeamType.None || team == ETeamType.Spectator)
		{
			team = ResolveClientTeam(passerClientId);
		}

		Broadcast(ECommentaryEventType.PassChain, team, chainCount);
	}

	private void HandleEnemyShotIntercepted(ulong catcherClientId, ETeamType catcherTeam, Vector3 catchPos, bool wasGoalHoming)
	{
		if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
		{
			return;
		}

		if (m_SubscribedMatchManager == null || m_SubscribedMatchManager.MatchState != MatchManager.EMatchState.Playing)
		{
			return;
		}

		bool isSave = wasGoalHoming || IsNearOwnDefendingGoal(catcherTeam, catchPos);
		ECommentaryEventType eventType = isSave ? ECommentaryEventType.GoalSave : ECommentaryEventType.PassCut;
		Broadcast(eventType, catcherTeam, 0);
	}

	private void HandleBallStealStartedFromEnemy(
		ulong stealerClientId,
		ulong victimClientId,
		ETeamType stealerTeam,
		ETeamType victimTeam,
		Vector3 stealPos)
	{
		if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
		{
			return;
		}

		if (m_SubscribedMatchManager == null || m_SubscribedMatchManager.MatchState != MatchManager.EMatchState.Playing)
		{
			return;
		}

		Broadcast(ECommentaryEventType.BallSteal, stealerTeam, 0);
	}

	private void EvaluateGoalChance()
	{
		if (m_SubscribedBall == null || !m_HasGoalPositions)
		{
			return;
		}

		float chanceCooldown = m_GoalChanceCooldownSeconds > 0.1f ? m_GoalChanceCooldownSeconds : m_DefaultGoalChanceCooldownSeconds;
		if (Time.unscaledTime - m_LastGoalChanceTime < chanceCooldown)
		{
			m_GoalChanceStayTimer = 0f;
			return;
		}

		float chanceDist = m_GoalChanceDistance > 0.1f ? m_GoalChanceDistance : m_DefaultGoalChanceDistance;
		float chanceDistSqr = chanceDist * chanceDist;
		Vector3 ballPos = m_SubscribedBall.transform.position;

		ETeamType attackingTeam = ETeamType.None;
		if (m_RedScoringGoalPos != Vector3.zero && (m_RedScoringGoalPos - ballPos).sqrMagnitude <= chanceDistSqr)
		{
			attackingTeam = ETeamType.Red;
		}
		else if (m_BlueScoringGoalPos != Vector3.zero && (m_BlueScoringGoalPos - ballPos).sqrMagnitude <= chanceDistSqr)
		{
			attackingTeam = ETeamType.Blue;
		}

		if (attackingTeam == ETeamType.None)
		{
			m_PendingGoalChanceTeam = ETeamType.None;
			m_GoalChanceStayTimer = 0f;
			return;
		}

		// ボールを相手チームが自陣側で保持しているだけの状況ではシュートチャンスと見なさない
		if (m_SubscribedBall.HasHolder)
		{
			ETeamType holderTeam = ResolveClientTeam(m_SubscribedBall.CurrentHolderId);
			if (holderTeam != ETeamType.None && holderTeam != attackingTeam)
			{
				m_PendingGoalChanceTeam = ETeamType.None;
				m_GoalChanceStayTimer = 0f;
				return;
			}
		}

		if (m_PendingGoalChanceTeam != attackingTeam)
		{
			m_PendingGoalChanceTeam = attackingTeam;
			m_GoalChanceStayTimer = 0f;
		}

		m_GoalChanceStayTimer += Time.deltaTime;
		if (m_GoalChanceStayTimer >= m_DefaultGoalChanceStaySeconds)
		{
			m_LastGoalChanceTime = Time.unscaledTime;
			m_GoalChanceStayTimer = 0f;
			m_PendingGoalChanceTeam = ETeamType.None;
			Broadcast(ECommentaryEventType.GoalChance, attackingTeam, 0);
		}
	}

	private void EvaluateBreakawayAttack()
	{
		if (m_SubscribedBall == null || !m_HasRedScoringGoal || !m_HasBlueScoringGoal || !m_SubscribedBall.HasHolder)
		{
			ResetBreakawayTracker();
			return;
		}

		float cooldown = m_BreakawayCooldownSeconds > 0.1f ? m_BreakawayCooldownSeconds : m_DefaultBreakawayCooldownSeconds;
		if (Time.unscaledTime - m_LastBreakawayTime < cooldown)
		{
			ResetBreakawayTracker();
			return;
		}

		ulong holderClientId = m_SubscribedBall.CurrentHolderId;
		ETeamType holderTeam = ResolveClientTeam(holderClientId);
		if (holderTeam != ETeamType.Red && holderTeam != ETeamType.Blue)
		{
			ResetBreakawayTracker();
			return;
		}

		PlayerBallCarrier holderCarrier = m_SubscribedBall.CurrentHolder;
		Vector3 holderPos = holderCarrier != null ? holderCarrier.transform.position : m_SubscribedBall.transform.position;

		Vector3 targetGoalPos = holderTeam == ETeamType.Red ? m_RedScoringGoalPos : m_BlueScoringGoalPos;
		Vector3 ownGoalPos = holderTeam == ETeamType.Red ? m_BlueScoringGoalPos : m_RedScoringGoalPos;

		float holderToTargetGoalSqr = (targetGoalPos - holderPos).sqrMagnitude;
		float holderToOwnGoalSqr = (ownGoalPos - holderPos).sqrMagnitude;
		// 相手ゴールより自陣ゴールに近い位置は敵陣進入前とみなす
		if (holderToTargetGoalSqr >= holderToOwnGoalSqr)
		{
			ResetBreakawayTracker();
			return;
		}

		if (!IsAheadOfAllEnemies(holderTeam, targetGoalPos, holderToTargetGoalSqr))
		{
			ResetBreakawayTracker();
			return;
		}

		if (m_PendingBreakawayClientId != holderClientId)
		{
			m_PendingBreakawayClientId = holderClientId;
			m_BreakawayStayTimer = 0f;
		}

		float requiredStay = m_BreakawayStaySeconds > 0.0f ? m_BreakawayStaySeconds : m_DefaultBreakawayStaySeconds;
		m_BreakawayStayTimer += Time.deltaTime;
		if (m_BreakawayStayTimer >= requiredStay)
		{
			m_LastBreakawayTime = Time.unscaledTime;
			ResetBreakawayTracker();
			Broadcast(ECommentaryEventType.BreakawayAttack, holderTeam, 0);
		}
	}

	private bool IsAheadOfAllEnemies(ETeamType holderTeam, Vector3 targetGoalPos, float holderToTargetGoalSqr)
	{
		if (NetworkManager.Singleton == null)
		{
			return false;
		}

		IReadOnlyList<NetworkClient> clients = NetworkManager.Singleton.ConnectedClientsList;
		if (clients == null || clients.Count == 0)
		{
			return false;
		}

		int enemyCount = 0;
		for (int i = 0; i < clients.Count; i++)
		{
			NetworkClient client = clients[i];
			if (client == null || client.PlayerObject == null || !client.PlayerObject.IsSpawned)
			{
				continue;
			}

			PlayerNetworkProfile profile = ResolvePlayerProfile(client.PlayerObject);
			if (profile == null)
			{
				continue;
			}

			ETeamType team = profile.Team;
			if (team != ETeamType.Red && team != ETeamType.Blue)
			{
				continue;
			}

			if (team == holderTeam)
			{
				continue;
			}

			enemyCount++;
			float enemyToTargetGoalSqr = (targetGoalPos - client.PlayerObject.transform.position).sqrMagnitude;
			if (enemyToTargetGoalSqr <= holderToTargetGoalSqr)
			{
				return false;
			}
		}

		return enemyCount > 0;
	}

	private PlayerNetworkProfile ResolvePlayerProfile(NetworkObject playerObject)
	{
		ulong networkObjectId = playerObject.NetworkObjectId;
		if (m_PlayerProfileCache.TryGetValue(networkObjectId, out PlayerNetworkProfile cachedProfile) && cachedProfile != null)
		{
			return cachedProfile;
		}

		PlayerNetworkProfile profile = playerObject.GetComponent<PlayerNetworkProfile>();
		if (profile != null)
		{
			m_PlayerProfileCache[networkObjectId] = profile;
		}

		return profile;
	}

	private void ResetBreakawayTracker()
	{
		m_BreakawayStayTimer = 0f;
		m_PendingBreakawayClientId = 0;
	}

	private void EvaluateAmbientCommentary()
	{
		float interval = m_AmbientIntervalSeconds > 1.0f ? m_AmbientIntervalSeconds : m_DefaultAmbientIntervalSeconds;
		if (Time.unscaledTime - m_LastBroadcastTime < interval)
		{
			return;
		}

		int redScore = m_SubscribedMatchManager.RedScore;
		int blueScore = m_SubscribedMatchManager.BlueScore;

		if (m_SubscribedBall != null && !m_SubscribedBall.HasHolder && !m_SubscribedBall.IsShotInFlight)
		{
			Broadcast(ECommentaryEventType.AmbientFreeBall, ETeamType.None, 0);
			return;
		}

		if (redScore == blueScore)
		{
			Broadcast(ECommentaryEventType.AmbientTied, ETeamType.None, 0);
		}
		else
		{
			ETeamType leadingTeam = redScore > blueScore ? ETeamType.Red : ETeamType.Blue;
			Broadcast(ECommentaryEventType.AmbientLead, leadingTeam, Mathf.Abs(redScore - blueScore));
		}
	}

	private bool IsNearOwnDefendingGoal(ETeamType defenderTeam, Vector3 position)
	{
		if (!m_HasGoalPositions)
		{
			return false;
		}

		// Redが守るのはBlueが得点するゴール、Blueが守るのはRedが得点するゴール
		Vector3 ownGoalPos = defenderTeam == ETeamType.Red ? m_BlueScoringGoalPos : m_RedScoringGoalPos;
		if (ownGoalPos == Vector3.zero)
		{
			return false;
		}

		float saveDist = m_GoalSaveDistance > 0.1f ? m_GoalSaveDistance : m_DefaultGoalSaveDistance;
		return (ownGoalPos - position).sqrMagnitude <= saveDist * saveDist;
	}

	private ETeamType ResolveClientTeam(ulong clientId)
	{
		if (clientId == 0 && NetworkManager.Singleton != null && !NetworkManager.Singleton.ConnectedClients.ContainsKey(clientId))
		{
			return ETeamType.None;
		}

		if (NetworkManager.Singleton != null &&
			NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out NetworkClient client) &&
			client.PlayerObject != null)
		{
			PlayerNetworkProfile profile = ResolvePlayerProfile(client.PlayerObject);
			if (profile != null)
			{
				m_ClientTeamCache[clientId] = profile.Team;
				return profile.Team;
			}
		}

		if (m_ClientTeamCache.TryGetValue(clientId, out ETeamType cachedTeam))
		{
			return cachedTeam;
		}

		return ETeamType.None;
	}

	private void ResetMatchStateTrackers()
	{
		m_HasStartedMatchCommentary = false;
		m_HasSent60Seconds = false;
		m_HasSent30Seconds = false;
		m_HasSent10Seconds = false;
		m_PreviousRemainingSeconds = -1;
		m_LastGoalChanceTime = -999f;
		m_GoalChanceStayTimer = 0f;
		m_PendingGoalChanceTeam = ETeamType.None;
		m_LastBreakawayTime = -999f;
		ResetBreakawayTracker();
		m_ClientTeamCache.Clear();
		m_PlayerProfileCache.Clear();
	}

	private void Broadcast(ECommentaryEventType eventType, ETeamType team, int primaryValue)
	{
		int redScore = m_SubscribedMatchManager != null ? m_SubscribedMatchManager.RedScore : 0;
		int blueScore = m_SubscribedMatchManager != null ? m_SubscribedMatchManager.BlueScore : 0;
		Broadcast(eventType, team, primaryValue, redScore, blueScore);
	}

	private void Broadcast(ECommentaryEventType eventType, ETeamType team, int primaryValue, int redScore, int blueScore)
	{
		if (m_SubscribedMatchManager == null || !m_SubscribedMatchManager.IsSpawned)
		{
			return;
		}

		m_LastBroadcastTime = Time.unscaledTime;
		SpectatorCommentaryMessage message = new SpectatorCommentaryMessage
		{
			m_EventType = eventType,
			m_Team = team,
			m_PrimaryValue = primaryValue,
			m_RedScore = redScore,
			m_BlueScore = blueScore,
			m_VariantSeed = (ushort)Random.Range(0, ushort.MaxValue)
		};

		m_SubscribedMatchManager.BroadcastSpectatorCommentary(in message);
	}
}
