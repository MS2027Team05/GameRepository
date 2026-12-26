using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// サーバー上で課題ごとの練習ボールをClientId単位で管理します。
/// 個別課題には本番ボールを使わず、練習を終えた時点で専用ボールを破棄します。
/// 本番ボールとの衝突は自由練習への配置完了に合わせてプレイヤー単位で復帰させます。
/// </summary>
internal sealed class TutorialBallManager
{
	private sealed class Entry
	{
		public BallController Ball { get; }
		public TutorialStep Step { get; }
		public Collider[] Colliders { get; }
		public float NextResetTime { get; set; }

		public Entry(BallController ball, TutorialStep step)
		{
			Ball = ball;
			Step = step;
			Colliders = ball.GetComponentsInChildren<Collider>(true);
		}
	}

	private readonly Dictionary<ulong, Entry> m_Balls = new Dictionary<ulong, Entry>();
	private readonly Dictionary<ulong, Collider[]> m_Players = new Dictionary<ulong, Collider[]>();
	private Collider[] m_MatchBallColliders;
	private readonly Dictionary<(Collider Ball, Collider Player), bool> m_MatchBallIgnoreStates =
		new Dictionary<(Collider, Collider), bool>();
	private readonly List<(Collider Ball, Collider Player)> m_RestoredMatchBallPairs =
		new List<(Collider, Collider)>();

	public void Initialize(NetworkManager manager, BallController matchBall)
	{
		Clear();
		foreach (NetworkClient client in manager.ConnectedClientsList)
		{
			if (client.PlayerObject != null)
			{
				RegisterPlayer(client.PlayerObject);
			}
		}
		m_MatchBallColliders = matchBall != null ? matchBall.GetComponentsInChildren<Collider>(true) : null;
	}

	public void RegisterPlayer(NetworkObject player)
	{
		if (player == null || !player.IsSpawned || m_Players.ContainsKey(player.OwnerClientId)) return;
		m_Players.Add(player.OwnerClientId, player.GetComponentsInChildren<Collider>(true));
	}

	public void UnregisterPlayer(ulong clientId)
	{
		if (!m_Players.TryGetValue(clientId, out Collider[] playerColliders)) return;
		if (m_MatchBallColliders != null)
		{
			foreach (Collider ball in m_MatchBallColliders)
			{
				foreach (Collider player in playerColliders)
				{
					RestoreMatchBallPair((ball, player));
				}
			}
		}
		m_Players.Remove(clientId);
	}

	// Serverでは全参加者、ClientではOwnerの物理判定だけを対象にします。
	public void RefreshMatchBallCollisions(MatchManager match)
	{
		if (!match.IsTutorialIsolationActive) return;
		// FixedUpdateからも呼ばれるため、達成済みボールの衝突分離を物理更新前に再適用します。
		if (match.IsServer) RefreshClearingBallPlayerCollisions();
		if (match.MatchBall == null) return;
		if (m_MatchBallColliders == null)
		{
			m_MatchBallColliders = match.MatchBall.GetComponentsInChildren<Collider>(true);
		}
		if (m_MatchBallColliders == null) return;

		if (!match.IsServer && match.NetworkManager != null)
		{
			RegisterPlayer(match.NetworkManager.LocalClient?.PlayerObject);
		}

		foreach (var pair in m_Players)
		{
			bool separate = !match.MatchBall.CanInteractWithClient(pair.Key);
			foreach (Collider ball in m_MatchBallColliders)
			{
				if (!IsActive(ball)) continue;
				foreach (Collider player in pair.Value)
				{
					if (ball == player || !IsActive(player)) continue;
					var key = (ball, player);
					if (separate)
					{
						bool ignored = Physics.GetIgnoreCollision(ball, player);
						if (!m_MatchBallIgnoreStates.ContainsKey(key)) m_MatchBallIgnoreStates.Add(key, ignored);
						if (!ignored) Physics.IgnoreCollision(ball, player, true);
					}
					else
					{
						RestoreMatchBallPair(key);
					}
				}
			}
		}
	}

	private static bool IsActive(Collider collider) =>
		collider != null && collider.enabled && collider.gameObject.activeInHierarchy;

	private void RestoreMatchBallPair((Collider Ball, Collider Player) key)
	{
		if (!m_MatchBallIgnoreStates.TryGetValue(key, out bool original)) return;
		if (!TryRestoreMatchBallPair(key, original)) return;
		m_MatchBallIgnoreStates.Remove(key);
	}

	private static bool TryRestoreMatchBallPair((Collider Ball, Collider Player) key, bool original)
	{
		if (key.Ball == null || key.Player == null) return true;
		if (!IsActive(key.Ball) || !IsActive(key.Player)) return false;
		Physics.IgnoreCollision(key.Ball, key.Player, original);
		return true;
	}

	public void RestorePendingMatchBallCollisions()
	{
		if (m_MatchBallIgnoreStates.Count == 0) return;
		m_RestoredMatchBallPairs.Clear();
		foreach (var pair in m_MatchBallIgnoreStates)
		{
			if (TryRestoreMatchBallPair(pair.Key, pair.Value)) m_RestoredMatchBallPairs.Add(pair.Key);
		}
		foreach (var key in m_RestoredMatchBallPairs)
		{
			m_MatchBallIgnoreStates.Remove(key);
		}
		m_RestoredMatchBallPairs.Clear();
	}

	public bool Prepare(ulong clientId, TutorialStep step, BallController prefab)
	{
		RemoveBall(clientId);
		if (!step.UsesBall) return true;
		if (prefab == null) return false;

		Transform spawn = step.BallSpawnPoint;
		BallController ball = Object.Instantiate(prefab, spawn.position, spawn.rotation);
		NetworkObject networkObject = ball.GetComponent<NetworkObject>();
		if (networkObject == null)
		{
			Object.Destroy(ball.gameObject);
			return false;
		}

		ball.ConfigureTutorialClient(clientId);
		// Server/Hostには物理演算用の実体を残し、他のクライアントへは生成しません。
		networkObject.CheckObjectVisibility = observerId =>
			observerId == clientId || observerId == NetworkManager.ServerClientId;
		networkObject.SpawnWithObservers = true;
		try
		{
			networkObject.Spawn(true);
		}
		catch (System.Exception exception)
		{
			Debug.LogException(exception, ball);
			if (networkObject.IsSpawned) networkObject.Despawn(true);
			else Object.Destroy(ball.gameObject);
			return false;
		}
		ball.SetMatchPaused(true);
		m_Balls.Add(clientId, new Entry(ball, step));
		RefreshCollisionIsolation();
		return true;
	}

	// Hostには他人の練習ボールの物理実体もあるため、接地・照準・カメラ検索から除外します。
	public bool IsHiddenBallCollider(MatchManager match, Collider collider)
	{
		// 達成済みボールは表示したまま、接地・照準・カメラの検索対象から除外します。
		if (BallController.IsTutorialClearingCollider(collider)) return true;

		// 個別練習中は本番ボールを照準・接地などのローカル検索からも除外します。
		if (m_MatchBallColliders != null && match.IsClient && match.NetworkManager != null &&
			match.NetworkManager.LocalClient?.PlayerObject != null &&
			!match.IsTutorialFreePractice(match.NetworkManager.LocalClientId))
		{
			foreach (Collider candidate in m_MatchBallColliders)
			{
				if (candidate == collider) return true;
			}
		}

		foreach (var pair in m_Balls)
		{
			if (!match.ShouldHideTutorialPlayer(pair.Key)) continue;
			foreach (Collider candidate in pair.Value.Colliders)
			{
				if (candidate == collider) return true;
			}
		}
		return false;
	}

	// 課題変更で破棄されたボールや別のプレイヤーのボールからの達成通知は拒否します。
	public bool IsCurrentBall(ulong clientId, TutorialStep step, BallController ball) =>
		ball != null && m_Balls.TryGetValue(clientId, out Entry entry) &&
		entry.Step == step && entry.Ball == ball;

	public void SetActive(ulong clientId)
	{
		if (m_Balls.TryGetValue(clientId, out Entry entry) && entry.Ball != null && entry.Ball.IsSpawned)
		{
			entry.Ball.SetMatchPaused(false);
		}
	}

	public void BeginStepClear(ulong clientId, TutorialStepClearTiming timing)
	{
		if (m_Balls.TryGetValue(clientId, out Entry entry) && entry.Ball != null && entry.Ball.IsSpawned)
		{
			entry.Ball.BeginTutorialClear(timing);
			RefreshClearingBallPlayerCollisions();
		}
	}

	public void Tick()
	{
		RefreshCollisionIsolation();
		foreach (Entry entry in m_Balls.Values)
		{
			BallController ball = entry.Ball;
			if (ball == null || !ball.IsSpawned || ball.IsTutorialClearing || ball.IsMatchPaused || ball.HasHolder ||
				ball.IsStealing || entry.Step.Contains(ball.transform.position) ||
				Time.time < entry.NextResetTime) continue;

			entry.NextResetTime = Time.time + 0.5f;
			if (!ball.RespawnAtInitialPosition())
			{
				Debug.LogWarning("[TutorialBallManager] 練習ボールの範囲外復帰に失敗しました。", ball);
			}
		}
	}

	// ボールの所持/解放でColliderが再有効化されるため、必要な無視設定だけ再適用します。
	// プレイヤー同士の物理・表示分離はTutorialPlayerIsolationが担当します。
	private void RefreshCollisionIsolation()
	{
		foreach (var pair in m_Balls)
		{
			Entry entry = pair.Value;
			bool isClearing = entry.Ball != null && entry.Ball.IsTutorialClearing;
			foreach (var player in m_Players)
			{
				if (isClearing || player.Key != pair.Key) IgnorePairs(entry.Colliders, player.Value);
			}
			IgnorePairs(entry.Colliders, m_MatchBallColliders);
			foreach (var other in m_Balls)
			{
				if (other.Key > pair.Key) IgnorePairs(entry.Colliders, other.Value.Colliders);
			}
		}
	}

	private void RefreshClearingBallPlayerCollisions()
	{
		foreach (Entry entry in m_Balls.Values)
		{
			if (entry.Ball == null || !entry.Ball.IsTutorialClearing) continue;
			foreach (Collider[] playerColliders in m_Players.Values)
			{
				IgnorePairs(entry.Colliders, playerColliders);
			}
		}
	}

	internal static void IgnorePairs(Collider[] left, Collider[] right)
	{
		if (left == null || right == null) return;
		foreach (Collider a in left)
		{
			if (a == null || !a.enabled || !a.gameObject.activeInHierarchy) continue;
			foreach (Collider b in right)
			{
				if (b == null || a == b || !b.enabled || !b.gameObject.activeInHierarchy) continue;
				if (!Physics.GetIgnoreCollision(a, b)) Physics.IgnoreCollision(a, b, true);
			}
		}
	}

	public void RemoveBall(ulong clientId)
	{
		if (!m_Balls.TryGetValue(clientId, out Entry entry)) return;
		m_Balls.Remove(clientId);
		DestroyBall(entry);
	}

	public void RemoveParticipant(ulong clientId)
	{
		RemoveBall(clientId);
		UnregisterPlayer(clientId);
	}

	private static void DestroyBall(Entry entry)
	{
		BallController ball = entry.Ball;
		if (ball == null || !ball.IsSpawned) return;
		// 達成演出済みのボールは初期位置に戻さず、その場で破棄します。
		if (!ball.IsTutorialClearing || ball.HasHolder)
		{
			ball.PrepareForSceneTransition();
		}
		ball.NetworkObject.Despawn(true);
	}

	public void Clear()
	{
		RestorePendingMatchBallCollisions();
		foreach (Entry entry in m_Balls.Values) DestroyBall(entry);
		m_Balls.Clear();
		m_Players.Clear();
		m_MatchBallColliders = null;
	}
}
