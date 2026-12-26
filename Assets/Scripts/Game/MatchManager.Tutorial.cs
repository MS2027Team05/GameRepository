using System;
using Unity.Netcode;
using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
#endif

/// <summary>
/// 試合開始前の個別課題・配置完了・自由練習への移行を管理します。
/// </summary>
public partial class MatchManager
{
	[Header("チュートリアル")]
	[SerializeField] private TutorialStage m_TutorialStage;
	private TutorialManager m_TutorialManager;
	private readonly TutorialBallManager m_TutorialBallManager = new TutorialBallManager();
	private readonly TutorialPlayerIsolation m_TutorialPlayerIsolation = new TutorialPlayerIsolation();
	private readonly TutorialConditionRunner m_TutorialConditionRunner = new TutorialConditionRunner();

	public bool IsTutorialIsolationActive => IsSpawned &&
		(MatchState == EMatchState.PreparingTutorial || MatchState == EMatchState.Tutorial);

	// 配置完了応答を受けた自由練習者同士だけ、個別分離を解除します。
	public bool IsTutorialFreePractice(ulong clientId) =>
		TryGetTutorialProgress(clientId, out TutorialPlayerProgress progress) &&
		progress.Phase == ETutorialPlayerPhase.FreePractice;

	internal bool HasTutorialFreePracticePlayer
	{
		get
		{
			for (int i = 0; i < m_TutorialPlayers.Count; i++)
			{
				if (m_TutorialPlayers[i].Phase == ETutorialPlayerPhase.FreePractice) return true;
			}
			return false;
		}
	}

	internal bool ShouldSeparateTutorialPlayers(ulong firstClientId, ulong secondClientId) =>
		IsTutorialIsolationActive && firstClientId != secondClientId &&
		!(IsTutorialFreePractice(firstClientId) && IsTutorialFreePractice(secondClientId));

	internal bool ShouldHideTutorialMarkers(ulong clientId) =>
		IsTutorialIsolationActive && !IsTutorialFreePractice(clientId);

	internal bool ShouldHideTutorialPlayer(ulong clientId)
	{
		// 観戦専用端末にはPlayerObjectがないため、従来どおり観戦表示を維持します。
		return IsTutorialIsolationActive && IsClient && NetworkManager != null &&
			NetworkManager.LocalClient?.PlayerObject != null &&
			ShouldSeparateTutorialPlayers(NetworkManager.LocalClientId, clientId);
	}

	internal bool ShouldIgnoreTutorialCollider(Collider collider) =>
		IsTutorialIsolationActive && collider != null &&
		(m_TutorialPlayerIsolation.IsHiddenCollider(this, collider) ||
			m_TutorialBallManager.IsHiddenBallCollider(this, collider));

	private void ApplyTutorialIsolationState()
	{
		if (IsTutorialIsolationActive)
		{
			m_TutorialPlayerIsolation.Activate(this);
			m_TutorialBallManager.RefreshMatchBallCollisions(this);
		}
		else
		{
			m_TutorialPlayerIsolation.Clear();
			// Server側の練習ボールは試合状態変更時に破棄済みです。
			if (!IsServer) m_TutorialBallManager.Clear();
		}
		PlayerNamePlate.RefreshAll();
	}

	private void HandleTutorialPlayerSpawned(PlayerController player)
	{
		if (!IsTutorialIsolationActive) return;
		m_TutorialPlayerIsolation.Register(player);
		if (IsServer || player.IsOwner) m_TutorialBallManager.RegisterPlayer(player.NetworkObject);
		m_TutorialPlayerIsolation.RefreshPresentation(this);
		m_TutorialPlayerIsolation.RefreshCollisions(this);
		m_TutorialBallManager.RefreshMatchBallCollisions(this);
	}

	internal void HandleTutorialPlayerDespawned(PlayerController player)
	{
		if (!IsTutorialIsolationActive || player == null) return;
		m_TutorialPlayerIsolation.Remove(player.OwnerClientId);
		if (IsServer || player.IsOwner) m_TutorialBallManager.UnregisterPlayer(player.OwnerClientId);
		m_TutorialPlayerIsolation.RefreshCollisions(this);
	}

	private void LateUpdate()
	{
		if (IsTutorialIsolationActive) m_TutorialPlayerIsolation.RefreshPresentation(this);
	}

	private void FixedUpdate()
	{
		if (IsTutorialIsolationActive)
		{
			m_TutorialPlayerIsolation.RefreshCollisions(this);
			m_TutorialBallManager.RefreshMatchBallCollisions(this);
		}
		else
		{
			// 所持中など無効だったColliderは、再配置で有効になった時点で元の衝突設定へ戻します。
			m_TutorialBallManager.RestorePendingMatchBallCollisions();
		}
	}

	private bool m_IsTutorialEnabledForMatch;
	private readonly NetworkList<TutorialPlayerProgress> m_TutorialPlayers = new NetworkList<TutorialPlayerProgress>();
	private readonly NetworkVariable<uint> m_TutorialSequence = new NetworkVariable<uint>();

	public event Action TutorialProgressChanged;

	public int TutorialParticipantCount => m_TutorialPlayers.Count;
	public int TutorialStepCount => m_TutorialStage != null ? m_TutorialStage.StepCount : 0;
	public int TutorialCompletedCount
	{
		get
		{
			int count = 0;
			for (int i = 0; i < m_TutorialPlayers.Count; i++)
			{
				if (m_TutorialPlayers[i].IsCompleted) count++;
			}
			return count;
		}
	}

	public bool IsTutorialParticipant(ulong clientId) =>
		TutorialManager.FindPlayerIndex(m_TutorialPlayers, clientId) >= 0;

	public bool IsTutorialCompleted(ulong clientId) =>
		TryGetTutorialProgress(clientId, out TutorialPlayerProgress progress) && progress.IsCompleted;

	public bool IsTutorialPlayerActive(ulong clientId) =>
		TryGetTutorialProgress(clientId, out TutorialPlayerProgress progress) &&
		progress.Phase == ETutorialPlayerPhase.ActiveStep;

	/// <summary>
	/// 現在の課題を達成し、次の課題への移行を待っているか取得します。
	/// </summary>
	public bool IsTutorialStepCleared(ulong clientId) =>
		IsTutorialIsolationActive &&
		TryGetTutorialProgress(clientId, out TutorialPlayerProgress progress) &&
		progress.Phase == ETutorialPlayerPhase.StepCleared;

	/// <summary>
	/// UIおよび演出用に、現在の課題達成から次の配置までの残り秒数を取得します。
	/// </summary>
	public bool TryGetTutorialStepClearRemainingSeconds(ulong clientId, out float remainingSeconds)
	{
		remainingSeconds = 0f;
		if (!IsTutorialIsolationActive || NetworkManager == null ||
			!TryGetTutorialProgress(clientId, out TutorialPlayerProgress progress) ||
			progress.Phase != ETutorialPlayerPhase.StepCleared)
		{
			return false;
		}
		remainingSeconds = (float)Math.Max(0d, progress.ClearTiming.EndsAt - NetworkManager.ServerTime.Time);
		return true;
	}

	public bool TryGetTutorialStepIndex(ulong clientId, out int stepIndex)
	{
		stepIndex = -1;
		if (!TryGetTutorialProgress(clientId, out TutorialPlayerProgress progress) || progress.IsCompleted)
		{
			return false;
		}
		stepIndex = progress.StepIndex;
		return true;
	}

	public bool TryGetTutorialStep(int stepIndex, out TutorialStep step)
	{
		step = null;
		return m_TutorialStage != null && m_TutorialStage.TryGetStep(stepIndex, out step);
	}

	internal bool TryResolveTutorialPlayerSpawn(int stepIndex, CapsuleCollider capsule, out Vector3 position, out Quaternion rotation)
	{
		position = default;
		rotation = Quaternion.identity;
		return TryGetTutorialStep(stepIndex, out TutorialStep step) &&
			m_TutorialStage.TryResolvePlayerSpawn(step, capsule, out position, out rotation);
	}

	private bool TryGetTutorialProgress(ulong clientId, out TutorialPlayerProgress progress)
	{
		int index = TutorialManager.FindPlayerIndex(m_TutorialPlayers, clientId);
		progress = index >= 0 ? m_TutorialPlayers[index] : default;
		return index >= 0;
	}

	private void EnsureTutorialStage()
	{
		if (m_TutorialStage == null)
		{
			m_TutorialStage = FindFirstObjectByType<TutorialStage>(FindObjectsInactive.Include);
		}

		if (m_TutorialStage != null &&
			(transform == m_TutorialStage.transform || transform.IsChildOf(m_TutorialStage.transform)))
		{
			Debug.LogError("[MatchManager] TutorialStageはMatchManagerと独立したGameObjectに配置してください。", this);
			m_TutorialStage = null;
		}
	}

	private void ApplyTutorialStageState(EMatchState state)
	{
		if (m_TutorialStage == null) return;

		// 配置要求より先に地形を有効にし、本番準備以降は試合の物理判定から除外します。
		bool active = state == EMatchState.Waiting ||
			state == EMatchState.PreparingTutorial || state == EMatchState.Tutorial;
		if (m_TutorialStage.gameObject.activeSelf != active)
		{
			m_TutorialStage.gameObject.SetActive(active);
		}
	}

	private void BeginTutorial()
	{
		if (m_TutorialStage == null)
		{
			Debug.LogError("[MatchManager] TutorialStageをGameSceneに配置してください。", this);
			return;
		}

		if (!m_TutorialStage.TryValidateConfiguration(out string error))
		{
			Debug.LogError($"[MatchManager] {error}", this);
			return;
		}

		m_TutorialManager.Begin(NetworkManager);
		if (m_TutorialPlayers.Count == 0)
		{
			Debug.LogWarning("[MatchManager] チュートリアル対象のプレイヤーが存在しません。", this);
			return;
		}

		m_TutorialConditionRunner.Clear();
		m_TutorialBallManager.Initialize(NetworkManager, m_Ball);
		m_TutorialSequence.Value++;
		m_MatchState.Value = EMatchState.PreparingTutorial;
		for (int i = 0; i < m_TutorialPlayers.Count; i++)
		{
			PrepareTutorialStep(i, 0);
		}
#if UNITY_EDITOR || DEVELOPMENT_BUILD
		Debug.Log($"[MatchManager] チュートリアル開始: {TutorialParticipantCount}人 / {TutorialStepCount}課題", this);
#endif
	}

	private bool TryGetTutorialPlayer(ulong clientId, out PlayerController controller)
	{
		controller = null;
		return NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client) &&
			client.PlayerObject != null && client.PlayerObject.IsSpawned &&
			client.PlayerObject.TryGetComponent(out controller);
	}

	private bool PrepareTutorialStep(int listIndex, int stepIndex)
	{
		TutorialPlayerProgress player = m_TutorialPlayers[listIndex];
		if (!TryGetTutorialStep(stepIndex, out TutorialStep step) ||
			!TryGetTutorialPlayer(player.ClientId, out PlayerController controller))
		{
			Debug.LogError($"[MatchManager] チュートリアルの配置に失敗しました: ClientId={player.ClientId}, Step={stepIndex}", this);
			return false;
		}

		m_TutorialConditionRunner.Remove(player.ClientId);
		m_TutorialManager.SetProgress(listIndex, stepIndex, ETutorialPlayerPhase.PreparingStep);
		if (!m_TutorialBallManager.Prepare(player.ClientId, step, m_TutorialStage.BallPrefab))
		{
			Debug.LogError($"[MatchManager] 練習ボールを生成できません: ClientId={player.ClientId}, Step={stepIndex}。Playerの進行は継続します。", this);
		}
		Transform spawn = step.PlayerSpawnPoint;
		bool forceRespawn = MatchState == EMatchState.PreparingTutorial;
		controller.PrepareForTutorialStep(spawn.position, spawn.rotation, stepIndex, forceRespawn);
		return true;
	}

	private void UpdateTutorialParticipants()
	{
		if (m_TutorialManager == null) return;
		bool isInitialPlacement = MatchState == EMatchState.PreparingTutorial;

		for (int i = 0; i < m_TutorialPlayers.Count; i++)
		{
			TutorialPlayerProgress player = m_TutorialPlayers[i];
			bool isPreparingStep = player.Phase == ETutorialPlayerPhase.PreparingStep;
			bool isPreparingPractice = player.Phase == ETutorialPlayerPhase.PreparingPractice;
			if ((!isPreparingStep && !isPreparingPractice) ||
				!TryGetTutorialPlayer(player.ClientId, out PlayerController controller) ||
				!controller.IsReadyForRestart)
			{
				continue;
			}

			ETutorialPlayerPhase nextPhase = isPreparingStep
				? ETutorialPlayerPhase.ActiveStep
				: ETutorialPlayerPhase.FreePractice;
			m_TutorialManager.SetProgress(i, player.StepIndex, nextPhase);
			if (!isInitialPlacement)
			{
				if (isPreparingStep) m_TutorialBallManager.SetActive(player.ClientId);
				controller.SetMatchActionEnabledOwnerRpc(true, false);
			}
#if UNITY_EDITOR || DEVELOPMENT_BUILD
			Debug.Log($"[MatchManager] ClientId={player.ClientId}: {nextPhase} Step={player.StepIndex + 1}/{TutorialStepCount}", this);
#endif
		}

		if (isInitialPlacement)
		{
			if (m_TutorialManager.AreAllParticipantsReadyForFirstStep)
			{
				m_MatchState.Value = EMatchState.Tutorial;
				for (int i = 0; i < m_TutorialPlayers.Count; i++)
				{
					m_TutorialBallManager.SetActive(m_TutorialPlayers[i].ClientId);
				}
				m_PlayerSpawner.SetMatchActionsEnabled(true);
			}
			return;
		}

		// 操作の成功通知を受けたフレームの処理を中断せず、進行管理側でまとめて適用します。
		for (int i = 0; i < m_TutorialPlayers.Count; i++)
		{
			TutorialPlayerProgress player = m_TutorialPlayers[i];
			if (player.Phase == ETutorialPlayerPhase.ActiveStep &&
				m_TutorialConditionRunner.TryConsumeCompletion(player.ClientId, m_TutorialSequence.Value, player.StepIndex))
			{
				BeginTutorialStepClear(i, player);
			}
			else if (player.Phase == ETutorialPlayerPhase.StepCleared &&
				NetworkManager.ServerTime.Time >= player.ClearTiming.EndsAt)
			{
				CompleteTutorialStep(i, player);
			}
		}

		if (m_TutorialManager.AreAllParticipantsReadyForMatch)
		{
			BeginRestartPreparation();
			return;
		}

		// 自由練習者がいる間だけ本番ボールを動かします。試合状態と時計はTutorialのままです。
		// 毎フレーム再設定すると速度がゼロになるため、停止状態が変わるときだけ更新します。
		if (m_Ball != null && m_Ball.IsSpawned)
		{
			bool hasFreePracticePlayer = HasTutorialFreePracticePlayer;
			if (hasFreePracticePlayer && m_Ball.IsMatchPaused)
			{
				m_Ball.SetMatchPaused(false);
			}
			else if (!hasFreePracticePlayer && !m_Ball.IsMatchPaused)
			{
				// 自由練習者が全員切断した場合は、再び初期配置で待機します。
				m_Ball.ResetForRestart();
			}
		}
		m_TutorialBallManager.Tick();
	}

	/// <summary>
	/// Owner側で特殊移動が実際に開始された時点の課題を保持するための情報を取得します。
	/// </summary>
	internal bool TryCaptureLocalTutorialSpecialMove(out uint sequence, out int stepIndex)
	{
		sequence = 0;
		stepIndex = -1;
		if (!IsSpawned || !IsClient || MatchState != EMatchState.Tutorial || NetworkManager == null ||
			!TryGetTutorialProgress(NetworkManager.LocalClientId, out TutorialPlayerProgress progress) ||
			progress.Phase != ETutorialPlayerPhase.ActiveStep ||
			!TryGetTutorialStep(progress.StepIndex, out TutorialStep step) ||
			step.Condition != ETutorialCondition.SpecialMove)
		{
			return false;
		}

		sequence = m_TutorialSequence.Value;
		stepIndex = progress.StepIndex;
		return true;
	}

	internal void NotifyLocalTutorialSpecialMoveLanded(uint sequence, int stepIndex)
	{
		if (!TryCaptureLocalTutorialSpecialMove(out uint currentSequence, out int currentStep) ||
			currentSequence != sequence || currentStep != stepIndex) return;
		NotifyTutorialSpecialMoveServerRpc(sequence, stepIndex);
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void NotifyTutorialSpecialMoveServerRpc(uint sequence, int stepIndex, RpcParams rpcParams = default)
	{
		// 移動はOwner権限で処理されるため、着地の成功通知を送信元・課題番号・条件で照合します。
		TryQueueTutorialCompletion(rpcParams.Receive.SenderClientId, sequence, stepIndex,
			ETutorialCondition.SpecialMove);
	}

	/// <summary>
	/// 専用ボールがサーバー上で操作に成功した場合のみ、現在の課題の達成候補にします。
	/// </summary>
	internal void NotifyTutorialBallConditionServer(BallController ball, ulong clientId, ETutorialCondition condition)
	{
		if (!IsServer || !IsSpawned || ball == null || !ball.IsSpawned || !ball.IsTutorialBall ||
			(condition != ETutorialCondition.BallSteal && condition != ETutorialCondition.Pass &&
				condition != ETutorialCondition.Shoot) ||
			!TryGetTutorialProgress(clientId, out TutorialPlayerProgress progress) ||
			!TryGetTutorialStep(progress.StepIndex, out TutorialStep step) ||
			!m_TutorialBallManager.IsCurrentBall(clientId, step, ball))
		{
			return;
		}

		TryQueueTutorialCompletion(clientId, m_TutorialSequence.Value, progress.StepIndex, condition);
	}

	/// <summary>
	/// 手動で現在の課題を完了する窓口です。達成条件がある課題の手動完了は開発時のみです。
	/// </summary>
	public void NotifyLocalTutorialStepCompleted()
	{
		if (!IsSpawned || !IsClient || MatchState != EMatchState.Tutorial)
		{
			return;
		}

		if (!TryGetTutorialProgress(NetworkManager.LocalClientId, out TutorialPlayerProgress progress) ||
			progress.Phase != ETutorialPlayerPhase.ActiveStep)
		{
			return;
		}

		NotifyTutorialStepCompletedServerRpc(m_TutorialSequence.Value, progress.StepIndex);
	}

	/// <summary>
	/// 第1段階の呼び出し元との互換用。現在は1課題分の完了を通知します。
	/// </summary>
	public void NotifyLocalTutorialCompleted() => NotifyLocalTutorialStepCompleted();

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void NotifyTutorialStepCompletedServerRpc(uint sequence, int stepIndex, RpcParams rpcParams = default)
	{
		TryQueueTutorialCompletion(rpcParams.Receive.SenderClientId, sequence, stepIndex, null);
	}

	private void TryQueueTutorialCompletion(ulong clientId, uint sequence, int stepIndex, ETutorialCondition? condition)
	{
		if (!IsServer || !IsSpawned || MatchState != EMatchState.Tutorial ||
			sequence != m_TutorialSequence.Value || m_TutorialManager == null ||
			!TryGetTutorialProgress(clientId, out TutorialPlayerProgress player) ||
			player.Phase != ETutorialPlayerPhase.ActiveStep || player.StepIndex != stepIndex ||
			!TryGetTutorialStep(stepIndex, out TutorialStep step))
		{
			return;
		}

		if (condition.HasValue)
		{
			if (condition.Value == ETutorialCondition.None || step.Condition != condition.Value) return;
		}
#if !UNITY_EDITOR && !DEVELOPMENT_BUILD
		// 本番ビルドでは自動達成条件を手動通知だけでスキップできないようにします。
		else if (step.Condition != ETutorialCondition.None)
		{
			return;
		}
#endif
		m_TutorialConditionRunner.QueueCompletion(clientId, sequence, stepIndex);
	}

	private void BeginTutorialStepClear(int index, TutorialPlayerProgress player)
	{
		TutorialStepClearTiming timing = new TutorialStepClearTiming(
			NetworkManager.ServerTime.Time, m_TutorialStage.StepCompletionDelay);
		// 次の課題へは進めず、現在の課題番号を保持したまま達成演出に移ります。
		m_TutorialManager.SetProgress(index, player.StepIndex, ETutorialPlayerPhase.StepCleared, timing);
		m_TutorialBallManager.BeginStepClear(player.ClientId, timing);
	}

	private void CompleteTutorialStep(int index, TutorialPlayerProgress player)
	{
		ulong clientId = player.ClientId;
		int stepIndex = player.StepIndex;
		int nextStep = stepIndex + 1;
		if (nextStep < TutorialStepCount)
		{
			PrepareTutorialStep(index, nextStep);
			return;
		}

		// 降下演出は未確定のため、既存の本番スポーン地点に仮配置します。
		m_TutorialBallManager.RemoveBall(clientId);
		if (m_PlayerSpawner.PreparePlayerForTutorialExit(clientId))
		{
			m_TutorialManager.SetProgress(index, stepIndex, ETutorialPlayerPhase.PreparingPractice);
		}
	}

	private void HandleTutorialProgressChanged(NetworkListEvent<TutorialPlayerProgress> changeEvent)
	{
		if (IsTutorialIsolationActive)
		{
			m_TutorialPlayerIsolation.RefreshPresentation(this);
			m_TutorialPlayerIsolation.RefreshCollisions(this);
			m_TutorialBallManager.RefreshMatchBallCollisions(this);
		}
		TutorialProgressChanged?.Invoke();
	}

#if UNITY_EDITOR || DEVELOPMENT_BUILD
	private void CheckDebugTutorialCompletionInput()
	{
		if (!IsSpawned || !IsClient || MatchState != EMatchState.Tutorial)
		{
			return;
		}

		Keyboard keyboard = Keyboard.current;
		if (keyboard != null && keyboard.f8Key.wasPressedThisFrame)
		{
			NotifyLocalTutorialStepCompleted();
		}
	}
#endif
}
