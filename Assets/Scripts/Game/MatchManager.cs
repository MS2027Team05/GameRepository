using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 試合の進行状態、残り時間、チーム得点をサーバー権限で管理します。
/// </summary>
public partial class MatchManager : NetworkBehaviour
{
	/// <summary>
	/// 現在の試合状態。
	/// </summary>
	public enum EMatchState : byte
	{
		Waiting = 0,
		Playing = 1,
		Finished = 2,
		Countdown = 3,
		PreparingRestart = 4,
		GoalCelebration = 5,
		GoalReplay = 6,
		OpeningCutscene = 7,
		Tutorial = 8,
		PreparingTutorial = 9,
	}

	/// <summary>
	/// ゴールリプレイを再生するタイミング設定。
	/// </summary>
	public enum EReplayTriggerMode : byte
	{
		AfterEveryGoal = 0,
		AfterMatchBestGoal = 1,
		Both = 2,
		Disabled = 3,
	}

	[SerializeField] private int m_MatchDurationSeconds;
	[SerializeField] private bool m_StartAutomatically;
	[Header("開始・リスタート")]
	[SerializeField, Min(0.1f)] private float m_CountdownDurationSeconds;
	[SerializeField] private PlayerSpawner m_PlayerSpawner;
	[SerializeField] private BallController m_Ball;

	[Header("試合終了・リザルト遷移")]
	[Tooltip("試合終了後、リザルトシーンへ遷移するまでの演出待機時間(秒)です。")]
	[SerializeField] private float m_FinishMatchTransitionDelay;
	[Tooltip("遷移先のリザルトシーン名です。空欄の場合はResultSceneが使用されます。")]
	[SerializeField] private string m_ResultSceneName;

	[Header("試合統計・称号設定")]
	[Tooltip("プレイヤー行動統計・個人表彰計測コンポーネントです(未設定時は同一オブジェクトまたはシーン内から自動取得・生成)。")]
	[SerializeField] private MatchStatsTracker m_StatsTracker;

	[Header("ゴールリプレイ設定")]
	[Tooltip("リプレイを再生するタイミングです(AfterEveryGoal: 検証用・毎ゴール後 / AfterMatchBestGoal: 実運用・試合終了後にベストゴールのみ)。")]
	[SerializeField] private EReplayTriggerMode m_ReplayTriggerMode;
	[Tooltip("リプレイ録画コンポーネントです(未設定時は同一オブジェクトまたはシーン内から自動取得・生成)。")]
	[SerializeField] private ReplayRecorder m_ReplayRecorder;
	[Tooltip("リプレイ再生コンポーネントです(未設定時は同一オブジェクトまたはシーン内から自動取得・生成)。")]
	[SerializeField] private ReplayPlayer m_ReplayPlayer;
	[Tooltip("クライアント応答が揃わない場合のリプレイ強制終了タイムアウト(秒、0以下で既定値10秒)。")]
	[SerializeField] private float m_ReplayTimeoutSeconds;

	[Header("オープニングカットシーン設定")]
	[Tooltip("オープニングカットシーン再生コンポーネントです(未設定時は同一オブジェクトまたはシーン内から自動取得)。")]
	[SerializeField] private OpeningCutscenePlayer m_OpeningCutscenePlayer;
	[Tooltip("クライアント応答が揃わない場合のオープニングカットシーン強制終了タイムアウト(秒、0以下で既定値30秒)。")]
	[SerializeField] private float m_OpeningCutsceneTimeoutSeconds;

	private const float m_SceneReadyTimeoutSeconds = 15.0f;

	private readonly NetworkVariable<double> m_CountdownEndTime = new NetworkVariable<double>();
	private readonly NetworkVariable<ETeamType> m_GoalScoringTeam = new NetworkVariable<ETeamType>(
		ETeamType.None,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Server);
	private readonly NetworkVariable<bool> m_IsInfiniteTimeEnabled = new NetworkVariable<bool>(
		false,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Server);
	private readonly NetworkVariable<bool> m_IsLobbyDebugInfiniteEnergyEnabled = new NetworkVariable<bool>(
		false,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Server);
	private double m_PlayTimeRemaining;
	private bool m_IsStartRequested;
	private bool m_IsGoalProcessing;
	private readonly HashSet<ulong> m_SceneReadyClients = new HashSet<ulong>();
	private double m_SceneReadyDeadlineTime;
	private readonly HashSet<ulong> m_PendingGoalEffectClients = new HashSet<ulong>();
	private readonly HashSet<ulong> m_PendingReplayClients = new HashSet<ulong>();
	private readonly HashSet<ulong> m_PendingOpeningCutsceneClients = new HashSet<ulong>();
	private uint m_GoalEffectSequence;
	private uint m_LocalGoalEffectSequence;
	private int m_LocalGoalEffectCount;
	private bool m_IsLocalGoalEffectPending;
	private uint m_ReplaySequence;
	private uint m_ActiveLocalReplaySequence;
	private double m_ReplayDeadlineTime;
	private uint m_OpeningCutsceneSequence;
	private uint m_ActiveLocalOpeningCutsceneSequence;
	private double m_OpeningCutsceneDeadlineTime;
	private bool m_IsInitialKickoffPending;

	private bool m_IsPostMatchReplay;
	private bool m_HasBestGoal;
	private float m_BestGoalScore;
	private IGoalHighlightEvaluator m_GoalHighlightEvaluator;

	[Header("ゴール判定のデバッグ設定")]
	[InspectorName("ゴール得点を1回に制限")]
	[Tooltip("ONにすると両ゴール共通で1回のプレーにつき1回の得点に制限します。リスタート完了時に制限を解除します。カウントダウン中は設定にかかわらず得点できません。")]
	[FormerlySerializedAs("m_DisableGoalScoreLimit")]
	[SerializeField] private bool m_LimitGoalScore;

	private readonly NetworkVariable<EMatchState> m_MatchState = new NetworkVariable<EMatchState>(
		EMatchState.Waiting,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Server);
	private readonly NetworkVariable<int> m_RemainingTimeSeconds = new NetworkVariable<int>(
		0,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Server);
	private readonly NetworkVariable<int> m_RedScore = new NetworkVariable<int>(
		0,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Server);
	private readonly NetworkVariable<int> m_BlueScore = new NetworkVariable<int>(
		0,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Server);

	private double m_MatchEndTime;
	private bool m_HasScoredGoal;
	private bool m_IsTransitioningToResult;

	/// <summary>
	/// シーン内でネットワーク生成されている試合管理インスタンス。
	/// </summary>
	public static MatchManager Instance { get; private set; }
	internal BallController MatchBall => m_Ball;

	/// <summary>
	/// 試合状態が変化した際に通知します。
	/// </summary>
	public event Action<EMatchState> MatchStateChanged;

	/// <summary>
	/// 残り時間が変化した際に秒単位で通知します。
	/// </summary>
	public event Action<int> RemainingTimeChanged;

	/// <summary>
	/// Redチームの得点が変化した際に通知します。
	/// </summary>
	public event Action<int> RedScoreChanged;

	/// <summary>
	/// Blueチームの得点が変化した際に通知します。
	/// </summary>
	public event Action<int> BlueScoreChanged;

	/// <summary>
	/// サーバーで確定したゴールの得点先チームを各表示端末へ通知します。
	/// </summary>
	public event Action<ETeamType> GoalScored;

	/// <summary>
	/// 時間無制限デバッグ設定の変化を通知します。
	/// </summary>
	public event Action<bool> InfiniteTimeEnabledChanged;

	/// <summary>
	/// サーバー側でゴールが確定した際に得点詳細情報を通知します。
	/// </summary>
	public event Action<GoalScoredDetail> GoalScoredDetailedServer;

	/// <summary>
	/// サーバーから配信された観戦カメラ向け実況イベントを全端末へ通知します。
	/// </summary>
	public event Action<SpectatorCommentaryMessage> SpectatorCommentaryReceived;

	/// <summary>
	/// ロビーまたはスタッフメニューから設定可能な時間無制限フラグ。
	/// </summary>
	public static bool IsInfiniteTimeDebugEnabled { get; set; }

	/// <summary>
	/// ロビーのデバッグモードで有効化された全端末向けの燃料無制限フラグ。
	/// </summary>
	public static bool IsInfiniteEnergyLobbyDebugEnabled { get; set; }

	/// <summary>
	/// 試合終了やロビー復帰時に、全デバッグ用フラグを初期値(OFF)へ戻します。
	/// </summary>
	public static void ResetDebugModeFlags()
	{
		IsInfiniteTimeDebugEnabled = false;
		IsInfiniteEnergyLobbyDebugEnabled = false;
		PlayerResourceController.IsInfiniteEnergyDebugEnabled = false;
	}

	/// <summary>
	/// 全端末で試合用デバッグフラグを初期値へ戻します。
	/// </summary>
	[Rpc(SendTo.Everyone)]
	public void ResetDebugModeFlagsRpc()
	{
		ResetDebugModeFlags();
	}

	public EMatchState MatchState => m_MatchState.Value;
	internal int MatchDurationSeconds => m_MatchDurationSeconds;
	// カウントダウンの終了時刻はプレー中も同期済みなので、途中参加端末も再開からの秒数を求められます。
	internal double PlaySegmentElapsedSeconds => NetworkManager != null ? System.Math.Max(0d, NetworkManager.ServerTime.Time - m_CountdownEndTime.Value) : 0d;
	public int RemainingTimeSeconds => m_RemainingTimeSeconds.Value;
	public int RedScore => m_RedScore.Value;
	public int BlueScore => m_BlueScore.Value;
	public ETeamType GoalScoringTeam => m_GoalScoringTeam.Value;
	public bool IsInfiniteTimeEnabled => IsSpawned ? m_IsInfiniteTimeEnabled.Value : IsInfiniteTimeDebugEnabled;
	public bool IsLobbyInfiniteEnergyEnabled => IsSpawned && m_IsLobbyDebugInfiniteEnergyEnabled.Value;
	public int CountdownRemainingSeconds => m_MatchState.Value == EMatchState.Countdown && NetworkManager != null
		? Mathf.Max(0, Mathf.CeilToInt((float)(m_CountdownEndTime.Value - NetworkManager.ServerTime.Time)))
		: 0;

	/// <summary>
	/// 試合終了時点で得点が高いチームを返します。同点の場合はNoneを返します。
	/// </summary>
	public ETeamType WinnerTeam
	{
		get
		{
			if (m_RedScore.Value == m_BlueScore.Value)
			{
				return ETeamType.None;
			}

			return m_RedScore.Value > m_BlueScore.Value ? ETeamType.Red : ETeamType.Blue;
		}
	}

	public override void OnNetworkSpawn()
	{
		if (Instance != null && Instance != this)
		{
			Debug.LogError("[MatchManager] シーン内に複数のMatchManagerが存在します。");
			enabled = false;
			return;
		}

		Instance = this;
		if (IsClient && Debug.isDebugBuild)
		{
			GameSoundBank.CueUnavailable += RecordMissingCue;
			SoundSystem.SoundManager.VoiceStarted += RecordStartedCue;
		}
		if (IsClient && TryGetComponent(out MatchSoundController sound))
		{
			sound.Bind(this, m_Ball);
		}
		EnsureTutorialStage();
		EnsureReplayComponents();
		EnsureOpeningCutscenePlayer();
		EnsureStatsTracker();
		if (m_GoalHighlightEvaluator == null)
		{
			m_GoalHighlightEvaluator = new DefaultGoalHighlightEvaluator();
		}
		SubscribeToNetworkVariables();
		PlayerController.OnAnyPlayerNetworkSpawned += HandleTutorialPlayerSpawned;

		if (IsServer)
		{
			m_TutorialManager = new TutorialManager(m_TutorialPlayers);
			m_IsTutorialEnabledForMatch = TutorialManager.ConsumeQueuedTutorial(gameObject.scene.name);
			NetworkManager.OnClientDisconnectCallback += HandleGoalEffectClientDisconnected;
			m_IsInfiniteTimeEnabled.Value = IsInfiniteTimeDebugEnabled;
			m_IsLobbyDebugInfiniteEnergyEnabled.Value = IsInfiniteEnergyLobbyDebugEnabled;
			ResetMatch();

			if (m_StartAutomatically)
			{
				StartMatch();
			}
		}

		if (IsClient)
		{
			StartCoroutine(NotifySceneReadyAfterFirstFramesCoroutine());
		}

		NotifyCurrentValues();
	}

	public override void OnNetworkDespawn()
	{
		GameSoundBank.CueUnavailable -= RecordMissingCue;
		SoundSystem.SoundManager.VoiceStarted -= RecordStartedCue;
		m_EarHistory.Clear();
		if (TryGetComponent(out MatchSoundController sound))
		{
			sound.Unbind();
		}
		if (IsServer)
		{
			NetworkManager.OnClientDisconnectCallback -= HandleGoalEffectClientDisconnected;
		}
		// Client側で設定した本番ボールとの衝突分離も解除します。
		m_TutorialConditionRunner.Clear();
		m_TutorialBallManager.Clear();
		m_ReplayPlayer?.Stop();
		m_OpeningCutscenePlayer?.Stop();
		m_IsLocalGoalEffectPending = false;
		m_LocalGoalEffectCount = 0;
		m_IsTransitioningToResult = false;
		m_SceneReadyClients.Clear();
		m_PendingGoalEffectClients.Clear();
		m_PendingReplayClients.Clear();
		m_PendingOpeningCutsceneClients.Clear();
		m_TutorialManager = null;
		PlayerController.OnAnyPlayerNetworkSpawned -= HandleTutorialPlayerSpawned;
		m_TutorialPlayerIsolation.Clear();
		PlayerNamePlate.RefreshAll();
		UnsubscribeFromNetworkVariables();

		if (Instance == this)
		{
			Instance = null;
		}
	}

	/// <summary>
	/// 将来の試合貢献度システムなどからカスタムのハイライト評価ロジックを差し替えます。
	/// </summary>
	public void SetGoalHighlightEvaluator(IGoalHighlightEvaluator evaluator)
	{
		if (evaluator != null)
		{
			m_GoalHighlightEvaluator = evaluator;
		}
	}

	private void EnsureReplayComponents()
	{
		if (m_ReplayRecorder == null)
		{
			m_ReplayRecorder = GetComponent<ReplayRecorder>();
			if (m_ReplayRecorder == null)
			{
				m_ReplayRecorder = FindFirstObjectByType<ReplayRecorder>();
			}
			if (m_ReplayRecorder == null)
			{
				m_ReplayRecorder = gameObject.AddComponent<ReplayRecorder>();
			}
		}

		if (m_ReplayPlayer == null)
		{
			m_ReplayPlayer = GetComponent<ReplayPlayer>();
			if (m_ReplayPlayer == null)
			{
				m_ReplayPlayer = FindFirstObjectByType<ReplayPlayer>();
			}
			if (m_ReplayPlayer == null)
			{
				m_ReplayPlayer = gameObject.AddComponent<ReplayPlayer>();
			}
		}
	}

	private void EnsureOpeningCutscenePlayer()
	{
		if (m_OpeningCutscenePlayer == null)
		{
			m_OpeningCutscenePlayer = GetComponent<OpeningCutscenePlayer>();
			if (m_OpeningCutscenePlayer == null)
			{
				m_OpeningCutscenePlayer = FindFirstObjectByType<OpeningCutscenePlayer>();
			}
		}
	}

	private void EnsureStatsTracker()
	{
		if (m_StatsTracker == null)
		{
			m_StatsTracker = GetComponent<MatchStatsTracker>();
			if (m_StatsTracker == null)
			{
				m_StatsTracker = FindFirstObjectByType<MatchStatsTracker>();
			}
			if (m_StatsTracker == null)
			{
				m_StatsTracker = gameObject.AddComponent<MatchStatsTracker>();
			}
		}
	}

	/// <summary>
	/// クライアント側で計測した行動統計スナップショットをサーバーへ送信します。
	/// </summary>
	public void SubmitClientStats(in ClientStatsSyncPayload payload)
	{
		if (!IsSpawned)
		{
			return;
		}

		EnsureStatsTracker();
		if (IsServer)
		{
			m_StatsTracker?.ApplyClientStats(payload.m_SenderClientId, in payload);
			return;
		}

		SubmitClientStatsServerRpc(payload);
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void SubmitClientStatsServerRpc(ClientStatsSyncPayload payload, RpcParams rpcParams = default)
	{
		EnsureStatsTracker();
		m_StatsTracker?.ApplyClientStats(rpcParams.Receive.SenderClientId, in payload);
	}

	private void Update()
	{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
		CheckDebugTutorialCompletionInput();
#endif
		if (IsSpawned && IsClient && m_IsLocalGoalEffectPending && m_LocalGoalEffectCount == 0)
		{
			m_IsLocalGoalEffectPending = false;
			CompleteGoalEffectServerRpc(m_LocalGoalEffectSequence);
		}

		if (!IsSpawned || !IsServer)
		{
			return;
		}

		if (m_IsStartRequested &&
			m_PlayerSpawner.IsSpawned &&
			m_PlayerSpawner.IsReady &&
			m_Ball.IsSpawned &&
			(AreAllDisplayClientsSceneReady() || NetworkManager.ServerTime.Time >= m_SceneReadyDeadlineTime) &&
			(!m_IsTutorialEnabledForMatch || TutorialManager.ArePlayingClientsSceneReady(NetworkManager, m_SceneReadyClients)))
		{
			m_IsStartRequested = false;
			if (m_IsInitialKickoffPending && m_IsTutorialEnabledForMatch)
			{
				BeginTutorial();
			}
			else
			{
				BeginRestartPreparation();
			}
		}

		if (m_MatchState.Value == EMatchState.PreparingTutorial ||
			m_MatchState.Value == EMatchState.Tutorial)
		{
			UpdateTutorialParticipants();
		}

		if (m_MatchState.Value == EMatchState.GoalCelebration && m_PendingGoalEffectClients.Count == 0)
		{
			if (ShouldPlayReplayAfterGoal())
			{
				BeginGoalReplay(useBestGoal: false);
			}
			else
			{
				BeginRestartPreparation();
			}
		}

		if (m_MatchState.Value == EMatchState.GoalReplay &&
			(m_PendingReplayClients.Count == 0 || NetworkManager.ServerTime.Time >= m_ReplayDeadlineTime))
		{
			CompleteGoalReplayPhase();
		}

		if (m_MatchState.Value == EMatchState.PreparingRestart && m_PlayerSpawner.ArePlayersReadyForRestart)
		{
			if (m_IsInitialKickoffPending)
			{
				m_IsInitialKickoffPending = false;
				BeginOpeningCutscene();
			}
			else
			{
				m_CountdownEndTime.Value = NetworkManager.ServerTime.Time + m_CountdownDurationSeconds;
				m_MatchState.Value = EMatchState.Countdown;
			}
		}

		if (m_MatchState.Value == EMatchState.OpeningCutscene &&
			(m_PendingOpeningCutsceneClients.Count == 0 || NetworkManager.ServerTime.Time >= m_OpeningCutsceneDeadlineTime))
		{
			CompleteOpeningCutscenePhase();
		}

		if (m_MatchState.Value == EMatchState.Countdown && NetworkManager.ServerTime.Time >= m_CountdownEndTime.Value)
		{
			m_MatchEndTime = NetworkManager.ServerTime.Time + m_PlayTimeRemaining;
			m_HasScoredGoal = false;
			m_MatchState.Value = EMatchState.Playing;
			m_Ball.SetMatchPaused(false);
			m_PlayerSpawner.SetMatchActionsEnabled(true);
		}

		if (m_MatchState.Value != EMatchState.Playing || m_IsInfiniteTimeEnabled.Value)
		{
			return;
		}

		int remainingSeconds = Mathf.Max(
			0,
			Mathf.CeilToInt((float)(m_MatchEndTime - NetworkManager.ServerTime.Time)));

		if (remainingSeconds != m_RemainingTimeSeconds.Value)
		{
			m_RemainingTimeSeconds.Value = remainingSeconds;
		}

		if (remainingSeconds <= 0)
		{
			FinishMatch();
		}
	}

	/// <summary>
	/// 得点と残り時間を初期化し、試合開始待ち状態へ戻します。
	/// </summary>
	public void ResetMatch()
	{
		if (!IsServer)
		{
			Debug.LogWarning("[MatchManager] 試合の初期化はサーバーのみ実行できます。");
			return;
		}

		m_HasScoredGoal = false;
		m_IsStartRequested = false;
		m_IsTransitioningToResult = false;
		m_IsInitialKickoffPending = true;
		m_TutorialConditionRunner.Clear();
		m_TutorialBallManager.Clear();
		m_TutorialManager?.Clear();
		m_GoalScoringTeam.Value = ETeamType.None;
		m_IsGoalProcessing = false;
		// 読込完了通知は同じScene内の試合初期化では保持し、切断・Despawn時に解除します。
		m_PendingGoalEffectClients.Clear();
		m_PendingReplayClients.Clear();
		m_PendingOpeningCutsceneClients.Clear();
		m_IsLocalGoalEffectPending = false;
		m_LocalGoalEffectCount = 0;
		m_IsPostMatchReplay = false;
		m_HasBestGoal = false;
		m_BestGoalScore = 0f;
		m_ReplayPlayer?.Stop();
		m_OpeningCutscenePlayer?.Stop();
		m_ReplayRecorder?.ResetForNewMatch();
		m_StatsTracker?.ResetMatchStats();
		SessionPlayerDataStore.Instance?.ClearLatestMatchAwards();
		m_CountdownEndTime.Value = 0d;
		m_PlayTimeRemaining = 0d;
		m_RedScore.Value = 0;
		m_BlueScore.Value = 0;
		m_RemainingTimeSeconds.Value = Mathf.Max(0, m_MatchDurationSeconds);
		m_MatchState.Value = EMatchState.Waiting;
		m_MatchEndTime = 0d;
		if (m_PlayerSpawner != null && m_PlayerSpawner.IsSpawned)
		{
			m_PlayerSpawner.SetMatchActionsEnabled(false);
		}
		if (m_Ball != null && m_Ball.IsSpawned)
		{
			m_Ball.SetMatchPaused(true);
		}
	}

	/// <summary>
	/// Inspectorで設定された制限時間を使用して試合を開始します。
	/// </summary>
	public void StartMatch()
	{
		if (!IsServer)
		{
			Debug.LogWarning("[MatchManager] 試合開始はサーバーのみ実行できます。");
			return;
		}

		if (m_MatchState.Value != EMatchState.Waiting || m_IsStartRequested)
		{
			return;
		}

		if (m_MatchDurationSeconds <= 0 || m_CountdownDurationSeconds <= 0f || m_PlayerSpawner == null || m_Ball == null)
		{
			Debug.LogError("[MatchManager] 制限時間とカウントダウン秒数を正の値にし、PlayerSpawnerとBallを設定してください。", this);
			return;
		}

		m_RemainingTimeSeconds.Value = m_MatchDurationSeconds;
		m_PlayTimeRemaining = m_MatchDurationSeconds;
		m_IsInitialKickoffPending = true;
		m_SceneReadyDeadlineTime = NetworkManager != null
			? NetworkManager.ServerTime.Time + m_SceneReadyTimeoutSeconds
			: 0d;
		// シーン内NetworkObjectの生成および全端末のGameScene読み込み完了まで待ちます。
		m_IsStartRequested = true;
	}

	/// <summary>
	/// サーバー権限で試合の時間無制限デバッグ設定を切り替えます。
	/// </summary>
	public void SetInfiniteTimeDebugEnabled(bool enabled)
	{
		IsInfiniteTimeDebugEnabled = enabled;
		if (!IsServer || !IsSpawned)
		{
			return;
		}

		if (m_IsInfiniteTimeEnabled.Value == enabled)
		{
			return;
		}

		if (m_MatchState.Value == EMatchState.Playing && NetworkManager != null)
		{
			if (enabled)
			{
				m_PlayTimeRemaining = Math.Max(0d, m_MatchEndTime - NetworkManager.ServerTime.Time);
				m_RemainingTimeSeconds.Value = Mathf.CeilToInt((float)m_PlayTimeRemaining);
			}
			else
			{
				m_MatchEndTime = NetworkManager.ServerTime.Time + Math.Max(1d, m_PlayTimeRemaining);
			}
		}

		m_IsInfiniteTimeEnabled.Value = enabled;
	}

	private IEnumerator NotifySceneReadyAfterFirstFramesCoroutine()
	{
		// シーン読み込み直後の初回描画スパイクを越えてから準備完了を報告します。
		yield return null;
		yield return null;

		// 既存の準備完了通知に各端末の試合音声の読み込み待ちを含めます。
		if (TryGetComponent(out MatchSoundController sound) && sound.HasPendingAudioPreload)
		{
			double deadline = Time.realtimeSinceStartupAsDouble + m_SceneReadyTimeoutSeconds;
			SoundSystem.SoundManager.ReportBgmDebug(null, "試合音声準備待ち開始", SoundSystem.SoundManager.EBgmDebugCategory.Waiting);
			while (IsSpawned && sound != null && sound.HasPendingAudioPreload && Time.realtimeSinceStartupAsDouble < deadline)
			{
				yield return null;
			}
			if (sound != null && sound.HasPendingAudioPreload)
			{
				Debug.LogWarning("[MatchManager] 試合音声の準備待ちがタイムアウトしました。");
				SoundSystem.SoundManager.ReportBgmDebug(null, "試合音声準備待ちタイムアウト", SoundSystem.SoundManager.EBgmDebugCategory.Waiting);
			}
			else
			{
				SoundSystem.SoundManager.ReportBgmDebug(null, "試合音声準備待ち終了", SoundSystem.SoundManager.EBgmDebugCategory.Waiting);
			}
		}

		if (IsSpawned)
		{
			NotifySceneReadyServerRpc();
		}
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void NotifySceneReadyServerRpc(RpcParams rpcParams = default)
	{
		m_SceneReadyClients.Add(rpcParams.Receive.SenderClientId);
	}

	private bool AreAllDisplayClientsSceneReady()
	{
		if (NetworkManager == null)
		{
			return true;
		}

		IReadOnlyList<NetworkClient> connectedClients = NetworkManager.ConnectedClientsList;
		for (int i = 0; i < connectedClients.Count; i++)
		{
			NetworkClient client = connectedClients[i];
			if (client.ClientId == Unity.Netcode.NetworkManager.ServerClientId && !IsHost)
			{
				continue;
			}

			if (!m_SceneReadyClients.Contains(client.ClientId))
			{
				return false;
			}
		}

		return true;
	}

	private void BeginOpeningCutscene()
	{
		EnsureOpeningCutscenePlayer();
		m_OpeningCutsceneSequence++;
		m_PendingOpeningCutsceneClients.Clear();
		CollectActiveDisplayClients(m_PendingOpeningCutsceneClients);

		float timeout = m_OpeningCutsceneTimeoutSeconds > 1.0f ? m_OpeningCutsceneTimeoutSeconds : 30.0f;
		m_OpeningCutsceneDeadlineTime = NetworkManager.ServerTime.Time + timeout;
		m_MatchState.Value = EMatchState.OpeningCutscene;

		PlayOpeningCutsceneRpc(m_OpeningCutsceneSequence);
	}

	[Rpc(SendTo.ClientsAndHost)]
	private void PlayOpeningCutsceneRpc(uint cutsceneSequence, RpcParams rpcParams = default)
	{
		if (rpcParams.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId)
		{
			return;
		}

		EnsureOpeningCutscenePlayer();
		m_ActiveLocalOpeningCutsceneSequence = cutsceneSequence;

		if (m_OpeningCutscenePlayer != null && m_OpeningCutscenePlayer.Play(OnLocalOpeningCutsceneFinished))
		{
			return;
		}

		CompleteOpeningCutsceneServerRpc(cutsceneSequence);
	}

	private void OnLocalOpeningCutsceneFinished()
	{
		if (IsSpawned)
		{
			CompleteOpeningCutsceneServerRpc(m_ActiveLocalOpeningCutsceneSequence);
		}
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void CompleteOpeningCutsceneServerRpc(uint cutsceneSequence, RpcParams rpcParams = default)
	{
		if (m_MatchState.Value == EMatchState.OpeningCutscene && cutsceneSequence == m_OpeningCutsceneSequence)
		{
			m_PendingOpeningCutsceneClients.Remove(rpcParams.Receive.SenderClientId);
		}
	}

	private void CompleteOpeningCutscenePhase()
	{
		m_PendingOpeningCutsceneClients.Clear();
		m_CountdownEndTime.Value = NetworkManager.ServerTime.Time + m_CountdownDurationSeconds;
		m_MatchState.Value = EMatchState.Countdown;
	}

	/// <summary>
	/// ホスト(サーバー)側のデバッグ操作として再生中のオープニングカットシーンを即座にスキップします。
	/// </summary>
	public void SkipOpeningCutscene()
	{
		if (!IsServer || !IsSpawned || m_MatchState.Value != EMatchState.OpeningCutscene)
		{
			return;
		}

		StopOpeningCutsceneClientsRpc();
		CompleteOpeningCutscenePhase();
	}

	[Rpc(SendTo.ClientsAndHost)]
	private void StopOpeningCutsceneClientsRpc(RpcParams rpcParams = default)
	{
		if (rpcParams.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId)
		{
			return;
		}

		EnsureOpeningCutscenePlayer();
		m_OpeningCutscenePlayer?.Stop(true);
	}

	private void BeginRestartPreparation()
	{
		// 再配置中は得点と試合時計を停止し、完了応答が揃うまでカウントを表示しません。
		m_MatchState.Value = EMatchState.PreparingRestart;
		m_CountdownEndTime.Value = 0d;
		m_PlayerSpawner.SetMatchActionsEnabled(false);
		if (!m_Ball.ResetForRestart())
		{
			Debug.LogError("[MatchManager] ボールの再配置に失敗したため、開始待ちへ戻します。", this);
			m_MatchState.Value = EMatchState.Waiting;
			return;
		}
		if (!m_PlayerSpawner.ResetPlayersForRestart(m_GoalScoringTeam.Value))
		{
			Debug.LogError("[MatchManager] プレイヤーの配置地点が未設定のため、開始待ちへ戻します。", this);
			m_MatchState.Value = EMatchState.Waiting;
		}
	}

	/// <summary>
	/// 指定チームへ得点を加算します。
	/// </summary>
	/// <param name="team">得点を加算するチーム。</param>
	/// <param name="amount">加算する得点。</param>
	/// <returns>得点を加算できた場合はtrue。</returns>
	public bool AddScore(ETeamType team, int amount = 1)
	{
		if (!IsServer)
		{
			Debug.LogWarning("[MatchManager] 得点の加算はサーバーのみ実行できます。");
			return false;
		}

		if (m_MatchState.Value != EMatchState.Playing || amount <= 0)
		{
			return false;
		}

		switch (team)
		{
			case ETeamType.Red:
				m_RedScore.Value += amount;
				return true;
			case ETeamType.Blue:
				m_BlueScore.Value += amount;
				return true;
			default:
				Debug.LogWarning("[MatchManager] 得点対象にはRedまたはBlueを指定してください。");
				return false;
		}
	}

	/// <summary>
	/// 両ゴール共通の得点制限を確認し、指定チームへ1点加算します。
	/// </summary>
	/// <param name="team">得点を加算するチーム。</param>
	/// <returns>得点を加算できた場合はtrue。</returns>
	public bool TryAddGoalScore(ETeamType team)
	{
		return TryAddGoalScore(team, Vector3.zero);
	}

	/// <summary>
	/// 両ゴール共通の得点制限を確認し、指定チームへ1点加算します。
	/// </summary>
	/// <param name="team">得点を加算するチーム。</param>
	/// <param name="goalPosition">得点が発生したゴールのワールド座標。</param>
	/// <returns>得点を加算できた場合はtrue。</returns>
	public bool TryAddGoalScore(ETeamType team, Vector3 goalPosition)
	{
		if (!isActiveAndEnabled || !IsSpawned || !IsServer ||
			m_MatchState.Value != EMatchState.Playing ||
			(!m_IsInfiniteTimeEnabled.Value && NetworkManager.ServerTime.Time >= m_MatchEndTime) ||
			m_IsGoalProcessing ||
			(m_LimitGoalScore && m_HasScoredGoal))
		{
			return false;
		}

		// 得点変更イベントから再度呼ばれても重複加算しないよう、先に制限を設定します。
		int redScoreBefore = m_RedScore.Value;
		int blueScoreBefore = m_BlueScore.Value;
		bool hadScoredGoal = m_HasScoredGoal;
		m_IsGoalProcessing = true;
		m_HasScoredGoal = true;
		if (!AddScore(team))
		{
			m_HasScoredGoal = hadScoredGoal;
			m_IsGoalProcessing = false;
			return false;
		}

		if (!m_IsInfiniteTimeEnabled.Value)
		{
			m_PlayTimeRemaining = Math.Max(0d, m_MatchEndTime - NetworkManager.ServerTime.Time);
			m_RemainingTimeSeconds.Value = Mathf.CeilToInt((float)m_PlayTimeRemaining);
		}

		float shotDistance = (m_Ball != null && goalPosition != Vector3.zero)
			? Vector3.Distance(m_Ball.LastReleaseOrigin, goalPosition)
			: 0f;
		ulong scorerClientId = m_Ball != null ? m_Ball.LastInteractingClientId : 0;
		ulong assistClientId = (m_Ball != null && m_Ball.WasFriendlyPassAssisted) ? m_Ball.LastAssistClientId : 0;
		int passChainCount = m_Ball != null ? m_Ball.CurrentPassChainCount : 0;

		EnsureStatsTracker();
		m_StatsTracker?.RecordGoalScored(scorerClientId, assistClientId, shotDistance);

		bool isNewBestGoal = EvaluateGoalHighlight(team, goalPosition, shotDistance, scorerClientId);
		GoalScoredDetailedServer?.Invoke(new GoalScoredDetail(
			team,
			redScoreBefore,
			blueScoreBefore,
			m_RedScore.Value,
			m_BlueScore.Value,
			assistClientId != 0 && assistClientId != scorerClientId,
			passChainCount,
			shotDistance,
			(float)m_PlayTimeRemaining));
		BeginGoalCelebration(team, isNewBestGoal, goalPosition);
		m_IsGoalProcessing = false;
		return true;
	}

	private bool EvaluateGoalHighlight(ETeamType team, Vector3 goalPosition, float shotDistance, ulong scorerClientId)
	{
		int passChainCount = m_Ball != null ? m_Ball.CurrentPassChainCount : 0;
		float contributorScore = m_StatsTracker != null ? m_StatsTracker.GetPlayerContributorScore(scorerClientId) : 0f;

		GoalHighlightContext context = new GoalHighlightContext
		{
			m_ScoringTeam = team,
			m_RedScoreAfterGoal = m_RedScore.Value,
			m_BlueScoreAfterGoal = m_BlueScore.Value,
			m_RemainingTimeSeconds = (float)m_PlayTimeRemaining,
			m_MatchDurationSeconds = m_MatchDurationSeconds,
			m_WasFriendlyPassAssist = m_Ball != null && m_Ball.WasFriendlyPassAssisted,
			m_ShotDistance = shotDistance,
			m_LastTouchClientId = scorerClientId,
			m_GoalSequence = m_GoalEffectSequence + 1,
			m_PassChainCount = passChainCount,
			m_ContributorActionScore = contributorScore
		};

		if (m_GoalHighlightEvaluator == null)
		{
			m_GoalHighlightEvaluator = new DefaultGoalHighlightEvaluator();
		}

		float highlightScore = m_GoalHighlightEvaluator.Evaluate(in context);
		if (!m_HasBestGoal || highlightScore >= m_BestGoalScore)
		{
			m_HasBestGoal = true;
			m_BestGoalScore = highlightScore;
			return true;
		}

		return false;
	}

	private void BeginGoalCelebration(ETeamType team, bool isNewBestGoal, Vector3 goalPosition)
	{
		m_GoalScoringTeam.Value = team;
		m_MatchState.Value = EMatchState.GoalCelebration;
		m_PlayerSpawner.SetMatchActionsEnabled(false, keepAerialMomentum: true);
		m_Ball.PauseForGoalPassThrough(goalPosition);
		m_GoalEffectSequence++;
		m_PendingGoalEffectClients.Clear();
		CollectActiveDisplayClients(m_PendingGoalEffectClients);
		NotifyGoalScoredRpc(team, m_GoalEffectSequence, isNewBestGoal);
	}

	[Rpc(SendTo.ClientsAndHost)]
	private void NotifyGoalScoredRpc(ETeamType team, uint sequence, bool isNewBestGoal, RpcParams rpcParams = default)
	{
		if (rpcParams.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId) return;
		EnsureReplayComponents();
		m_LocalGoalEffectSequence = sequence;
		m_LocalGoalEffectCount = 0;
		m_IsLocalGoalEffectPending = true;
		m_ReplayRecorder?.NotifyGoalScored(team, sequence, isNewBestGoal);
		GoalScored?.Invoke(team);
	}

	/// <summary>
	/// サーバー側から観戦カメラ向けの実況イベントを全端末へ配信します。
	/// </summary>
	public void BroadcastSpectatorCommentary(in SpectatorCommentaryMessage message)
	{
		if (!IsSpawned || !IsServer)
		{
			return;
		}

		NotifySpectatorCommentaryRpc(message);
	}

	[Rpc(SendTo.Everyone, Delivery = RpcDelivery.Unreliable)]
	private void NotifySpectatorCommentaryRpc(SpectatorCommentaryMessage message, RpcParams rpcParams = default)
	{
		if (rpcParams.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId)
		{
			return;
		}

		SpectatorCommentaryReceived?.Invoke(message);
	}

	private bool ShouldPlayReplayAfterGoal()
	{
		return m_ReplayTriggerMode == EReplayTriggerMode.AfterEveryGoal ||
			m_ReplayTriggerMode == EReplayTriggerMode.Both;
	}

	private bool ShouldPlayReplayAfterMatch()
	{
		return m_ReplayTriggerMode == EReplayTriggerMode.AfterMatchBestGoal ||
			m_ReplayTriggerMode == EReplayTriggerMode.Both;
	}

	private void BeginGoalReplay(bool useBestGoal)
	{
		EnsureReplayComponents();
		m_ReplaySequence++;
		m_PendingReplayClients.Clear();
		CollectActiveDisplayClients(m_PendingReplayClients);

		float timeout = m_ReplayTimeoutSeconds > 1.0f ? m_ReplayTimeoutSeconds : 10.0f;
		m_ReplayDeadlineTime = NetworkManager.ServerTime.Time + timeout;
		m_MatchState.Value = EMatchState.GoalReplay;
		m_Ball?.SetMatchPaused(true);
		m_PlayerSpawner?.SetMatchActionsEnabled(false);

		PlayGoalReplayRpc(useBestGoal, m_ReplaySequence);
	}

	[Rpc(SendTo.ClientsAndHost)]
	private void PlayGoalReplayRpc(bool useBestGoal, uint replaySequence, RpcParams rpcParams = default)
	{
		if (rpcParams.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId) return;
		EnsureReplayComponents();
		m_ActiveLocalReplaySequence = replaySequence;
		m_ReplayRecorder?.ForceFinalizePendingClip();

		ReplayClipData clip = useBestGoal
			? m_ReplayRecorder?.BestGoalClip
			: m_ReplayRecorder?.LatestGoalClip;

		if (clip != null && clip.IsValid && m_ReplayPlayer != null &&
			m_ReplayPlayer.Play(clip, OnLocalReplayPlaybackFinished, useBestGoal, GetComponent<MatchSoundController>()))
		{
			return;
		}

		CompleteGoalReplayServerRpc(replaySequence);
	}

	private void OnLocalReplayPlaybackFinished()
	{
		if (IsSpawned)
		{
			CompleteGoalReplayServerRpc(m_ActiveLocalReplaySequence);
		}
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void CompleteGoalReplayServerRpc(uint replaySequence, RpcParams rpcParams = default)
	{
		if (m_MatchState.Value == EMatchState.GoalReplay && replaySequence == m_ReplaySequence)
		{
			m_PendingReplayClients.Remove(rpcParams.Receive.SenderClientId);
		}
	}

	private void CompleteGoalReplayPhase()
	{
		m_PendingReplayClients.Clear();
		if (m_IsPostMatchReplay)
		{
			m_IsPostMatchReplay = false;
			FinalizeMatchAndTransition();
		}
		else
		{
			BeginRestartPreparation();
		}
	}

	private void CollectActiveDisplayClients(HashSet<ulong> targetSet)
	{
		targetSet.Clear();
		IReadOnlyList<NetworkClient> connectedClients = NetworkManager.ConnectedClientsList;
		for (int i = 0; i < connectedClients.Count; i++)
		{
			NetworkClient client = connectedClients[i];
			if (client.ClientId != Unity.Netcode.NetworkManager.ServerClientId || IsHost)
			{
				targetSet.Add(client.ClientId);
			}
		}
	}

	/// <summary>
	/// この端末で再生を開始したエフェクトを完了待ちへ登録します。
	/// </summary>
	public uint RegisterLocalGoalEffect()
	{
		if (m_IsLocalGoalEffectPending) m_LocalGoalEffectCount++;
		return m_LocalGoalEffectSequence;
	}

	/// <summary>
	/// 現在の得点演出に属するエフェクトの完了を受け付けます。
	/// </summary>
	public void CompleteLocalGoalEffect(uint sequence)
	{
		if (m_IsLocalGoalEffectPending && sequence == m_LocalGoalEffectSequence && m_LocalGoalEffectCount > 0)
		{
			m_LocalGoalEffectCount--;
		}
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void CompleteGoalEffectServerRpc(uint sequence, RpcParams rpcParams = default)
	{
		if (m_MatchState.Value == EMatchState.GoalCelebration && sequence == m_GoalEffectSequence)
		{
			m_PendingGoalEffectClients.Remove(rpcParams.Receive.SenderClientId);
		}
	}

	private void HandleGoalEffectClientDisconnected(ulong clientId)
	{
		m_SceneReadyClients.Remove(clientId);
		m_PendingGoalEffectClients.Remove(clientId);
		m_PendingReplayClients.Remove(clientId);
		m_PendingOpeningCutsceneClients.Remove(clientId);
		if (m_MatchState.Value == EMatchState.PreparingTutorial ||
			m_MatchState.Value == EMatchState.Tutorial)
		{
			m_TutorialConditionRunner.Remove(clientId);
			m_TutorialBallManager.RemoveParticipant(clientId);
			m_TutorialManager?.RemoveParticipant(clientId);
		}
	}

	/// <summary>
	/// 現在の得点を保持したまま試合を終了し、必要に応じてベストゴールリプレイ後にリザルトシーンへ遷移します。
	/// </summary>
	public void FinishMatch()
	{
		if (!IsServer)
		{
			Debug.LogWarning("[MatchManager] 試合終了はサーバーのみ実行できます。");
			return;
		}

		m_RemainingTimeSeconds.Value = 0;
		m_PendingGoalEffectClients.Clear();
		m_IsLocalGoalEffectPending = false;
		m_IsStartRequested = false;
		m_PlayerSpawner?.SetMatchActionsEnabled(false);
		m_Ball?.SetMatchPaused(true);

		// 試合結果を永続ストアへ保存
		if (SessionPlayerDataStore.Instance != null)
		{
			SessionPlayerDataStore.Instance.SetMatchResult(m_RedScore.Value, m_BlueScore.Value, WinnerTeam);
		}

		if (ShouldPlayReplayAfterMatch() && m_HasBestGoal)
		{
			m_IsPostMatchReplay = true;
			BeginGoalReplay(useBestGoal: true);
			return;
		}

		FinalizeMatchAndTransition();
	}

	/// <summary>
	/// 指定されたシーン名がリザルトシーンに該当するかを判定します。
	/// </summary>
	public bool IsResultSceneName(string sceneName)
	{
		if (string.IsNullOrEmpty(sceneName))
		{
			return false;
		}

		string configuredScene = !string.IsNullOrEmpty(m_ResultSceneName) ? m_ResultSceneName : "ResultScene";
		return string.Equals(sceneName, configuredScene, StringComparison.OrdinalIgnoreCase) ||
			string.Equals(sceneName, "ResultScene", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// デバッグ操作等から試合を即時終了し、統計・個人表彰の確定と同期を行った上でリザルトシーンへ遷移します。
	/// </summary>
	public void ForceFinishMatchToResult(string resultSceneNameOverride = null)
	{
		if (!IsServer || !IsSpawned)
		{
			Debug.LogWarning("[MatchManager] 強制リザルト遷移はサーバーのみ実行できます。");
			return;
		}

		if (m_IsTransitioningToResult)
		{
			return;
		}

		m_IsPostMatchReplay = false;
		m_RemainingTimeSeconds.Value = 0;
		m_PendingGoalEffectClients.Clear();
		m_PendingReplayClients.Clear();
		m_PendingOpeningCutsceneClients.Clear();
		m_IsLocalGoalEffectPending = false;
		m_IsStartRequested = false;

		m_ReplayPlayer?.Stop(true);
		m_OpeningCutscenePlayer?.Stop(true);
		m_PlayerSpawner?.SetMatchActionsEnabled(false);
		m_Ball?.SetMatchPaused(true);

		if (SessionPlayerDataStore.Instance != null)
		{
			SessionPlayerDataStore.Instance.SetMatchResult(m_RedScore.Value, m_BlueScore.Value, WinnerTeam);
		}

		FinalizeMatchAndTransition(0.25f, resultSceneNameOverride);
	}

	private void FinalizeMatchAndTransition(float? transitionDelayOverride = null, string resultSceneNameOverride = null)
	{
		if (m_IsTransitioningToResult)
		{
			return;
		}

		m_IsTransitioningToResult = true;
		m_MatchState.Value = EMatchState.Finished;
		StartCoroutine(TransitionToResultSceneCoroutine(transitionDelayOverride, resultSceneNameOverride));
	}

	/// <summary>
	/// 演出待機・統計確定・クライアント同期後、全クライアントを同期してリザルトシーンへ遷移させます。
	/// </summary>
	private IEnumerator TransitionToResultSceneCoroutine(float? transitionDelayOverride = null, string resultSceneNameOverride = null)
	{
		float delay = transitionDelayOverride.HasValue
			? Mathf.Max(0.1f, transitionDelayOverride.Value)
			: Mathf.Max(0.25f, m_FinishMatchTransitionDelay);
		yield return new WaitForSeconds(delay);

		EnsureStatsTracker();
		if (m_StatsTracker != null)
		{
			List<PlayerMatchSummary> summaries = m_StatsTracker.FinalizeAndBuildSummaries(
				m_RedScore.Value,
				m_BlueScore.Value,
				out ExhibitionStatsSnapshot exhibitionSnapshot);

			var playerDatas = new LobbyPlayerData[summaries.Count];
			var statsArray = new PlayerMatchStats[summaries.Count];
			var awardCounts = new int[summaries.Count];
			int totalAwards = 0;

			for (int i = 0; i < summaries.Count; i++)
			{
				playerDatas[i] = summaries[i].m_PlayerData;
				statsArray[i] = summaries[i].m_Stats;
				int count = summaries[i].m_Awards != null ? summaries[i].m_Awards.Length : 0;
				awardCounts[i] = count;
				totalAwards += count;
			}

			var flatAwards = new PlayerAwardEntry[totalAwards];
			int cursor = 0;
			for (int i = 0; i < summaries.Count; i++)
			{
				PlayerAwardEntry[] awards = summaries[i].m_Awards;
				if (awards == null)
				{
					continue;
				}

				for (int j = 0; j < awards.Length; j++)
				{
					flatAwards[cursor++] = awards[j];
				}
			}

			SessionPlayerDataStore.EnsureInstance().SetMatchAwardsAndStats(summaries, exhibitionSnapshot);
			SyncMatchAwardsClientRpc(
				m_RedScore.Value,
				m_BlueScore.Value,
				(byte)WinnerTeam,
				playerDatas,
				statsArray,
				awardCounts,
				flatAwards,
				exhibitionSnapshot);

			// ClientRpcが全端末へ到達してからリザルトシーンをロードします。
			yield return new WaitForSeconds(0.15f);
		}

		// プレイヤー破棄前にボールの所持・親子関係を確実に解除します。
		if (m_Ball != null && m_Ball.IsSpawned)
		{
			m_Ball.PrepareForSceneTransition();
		}

		// 試合終了ごとに全端末のデバッグモード設定を初期化します。
		ResetDebugModeFlagsRpc();

		m_TutorialConditionRunner.Clear();
		m_TutorialBallManager.Clear();
		// 動的生成されたプレイヤーNetworkObjectが次シーンへ残存しないよう一括Despawnします。
		PlayerSpawner spawner = FindFirstObjectByType<PlayerSpawner>();
		if (spawner != null)
		{
			spawner.DespawnAllPlayers();
		}

		string targetScene = !string.IsNullOrEmpty(resultSceneNameOverride)
			? resultSceneNameOverride
			: (!string.IsNullOrEmpty(m_ResultSceneName) ? m_ResultSceneName : "ResultScene");

		if (NetworkManager != null && NetworkManager.SceneManager != null)
		{
			NetworkSceneTimeoutController.LoadNetworkScene(targetScene, UnityEngine.SceneManagement.LoadSceneMode.Single);
		}
		else
		{
			UnityEngine.SceneManagement.SceneManager.LoadScene(targetScene);
		}
	}

	[Rpc(SendTo.ClientsAndHost)]
	private void SyncMatchAwardsClientRpc(
		int redScore,
		int blueScore,
		byte winnerTeamByte,
		LobbyPlayerData[] playerDatas,
		PlayerMatchStats[] statsArray,
		int[] awardCounts,
		PlayerAwardEntry[] flatAwards,
		ExhibitionStatsSnapshot exhibitionStats,
		RpcParams rpcParams = default)
	{
		if (rpcParams.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId)
		{
			return;
		}

		if (IsServer)
		{
			return;
		}

		SessionPlayerDataStore store = SessionPlayerDataStore.EnsureInstance();
		store.SetMatchResult(redScore, blueScore, (ETeamType)winnerTeamByte);

		int playerCount = playerDatas != null ? playerDatas.Length : 0;
		var summaries = new List<PlayerMatchSummary>(playerCount);
		int cursor = 0;
		for (int i = 0; i < playerCount; i++)
		{
			int count = (awardCounts != null && i < awardCounts.Length) ? Mathf.Max(0, awardCounts[i]) : 0;
			var awards = new PlayerAwardEntry[count];
			for (int j = 0; j < count; j++)
			{
				if (flatAwards != null && cursor < flatAwards.Length)
				{
					awards[j] = flatAwards[cursor++];
				}
			}

			summaries.Add(new PlayerMatchSummary
			{
				m_PlayerData = playerDatas[i],
				m_Stats = (statsArray != null && i < statsArray.Length) ? statsArray[i] : default,
				m_Awards = awards
			});
		}

		store.SetMatchAwardsAndStats(summaries, exhibitionStats);
	}

	private void SubscribeToNetworkVariables()
	{
		m_MatchState.OnValueChanged += HandleMatchStateChanged;
		m_RemainingTimeSeconds.OnValueChanged += HandleRemainingTimeChanged;
		m_RedScore.OnValueChanged += HandleRedScoreChanged;
		m_BlueScore.OnValueChanged += HandleBlueScoreChanged;
		m_IsInfiniteTimeEnabled.OnValueChanged += HandleInfiniteTimeEnabledChanged;
		m_TutorialPlayers.OnListChanged += HandleTutorialProgressChanged;
	}

	private void UnsubscribeFromNetworkVariables()
	{
		m_MatchState.OnValueChanged -= HandleMatchStateChanged;
		m_RemainingTimeSeconds.OnValueChanged -= HandleRemainingTimeChanged;
		m_RedScore.OnValueChanged -= HandleRedScoreChanged;
		m_BlueScore.OnValueChanged -= HandleBlueScoreChanged;
		m_IsInfiniteTimeEnabled.OnValueChanged -= HandleInfiniteTimeEnabledChanged;
		m_TutorialPlayers.OnListChanged -= HandleTutorialProgressChanged;
	}

	private void NotifyCurrentValues()
	{
		ApplyTutorialStageState(m_MatchState.Value);
		ApplyTutorialIsolationState();
		MatchStateChanged?.Invoke(m_MatchState.Value);
		RemainingTimeChanged?.Invoke(m_RemainingTimeSeconds.Value);
		RedScoreChanged?.Invoke(m_RedScore.Value);
		BlueScoreChanged?.Invoke(m_BlueScore.Value);
		InfiniteTimeEnabledChanged?.Invoke(IsInfiniteTimeEnabled);
		TutorialProgressChanged?.Invoke();
	}

	private void HandleMatchStateChanged(EMatchState previousValue, EMatchState newValue)
	{
		if (IsServer && (previousValue == EMatchState.PreparingTutorial || previousValue == EMatchState.Tutorial) &&
			newValue != EMatchState.PreparingTutorial && newValue != EMatchState.Tutorial)
		{
			m_TutorialConditionRunner.Clear();
			m_TutorialBallManager.Clear();
		}
		ApplyTutorialStageState(newValue);
		bool wasIsolated = previousValue == EMatchState.PreparingTutorial || previousValue == EMatchState.Tutorial;
		bool isIsolated = newValue == EMatchState.PreparingTutorial || newValue == EMatchState.Tutorial;
		if (wasIsolated != isIsolated) ApplyTutorialIsolationState();
		if (previousValue == EMatchState.GoalCelebration && newValue != EMatchState.GoalCelebration)
		{
			m_IsLocalGoalEffectPending = false;
			m_LocalGoalEffectCount = 0;
		}

		if (previousValue == EMatchState.GoalReplay && newValue != EMatchState.GoalReplay)
		{
			m_ReplayPlayer?.Stop(true);
		}

		if (previousValue == EMatchState.OpeningCutscene && newValue != EMatchState.OpeningCutscene)
		{
			m_OpeningCutscenePlayer?.Stop(true);
		}

		if (newValue == EMatchState.Waiting)
		{
			m_ReplayPlayer?.Stop();
			m_OpeningCutscenePlayer?.Stop();
			m_ReplayRecorder?.ResetForNewMatch();
		}

		if (newValue == EMatchState.Finished && SessionPlayerDataStore.Instance != null)
		{
			SessionPlayerDataStore.Instance.SetMatchResult(m_RedScore.Value, m_BlueScore.Value, WinnerTeam);
		}

		MatchStateChanged?.Invoke(newValue);
	}

	private void HandleRemainingTimeChanged(int previousValue, int newValue)
	{
		RemainingTimeChanged?.Invoke(newValue);
	}

	private void HandleRedScoreChanged(int previousValue, int newValue)
	{
		RedScoreChanged?.Invoke(newValue);
	}

	private void HandleBlueScoreChanged(int previousValue, int newValue)
	{
		BlueScoreChanged?.Invoke(newValue);
	}

	private void HandleInfiniteTimeEnabledChanged(bool previousValue, bool newValue)
	{
		InfiniteTimeEnabledChanged?.Invoke(newValue);
	}
}
