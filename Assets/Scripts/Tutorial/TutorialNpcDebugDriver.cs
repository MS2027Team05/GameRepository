using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// チュートリアルNPCとチュートリアルボールをGameScene上で単体検証するためのデバッグ用ドライバー。
/// 検証完了後は削除することを想定しています。
/// </summary>
public sealed class TutorialNpcDebugDriver : MonoBehaviour
{
	[Header("検証対象オブジェクト(シーン配置済み)")]
	[SerializeField] private TutorialNpcController m_Npc;
	[SerializeField] private BallController m_TutorialBall;

	[Header("NPCプロファイルプリセット")]
	[SerializeField] private TutorialNpcProfilePreset m_EnemyPreset;
	[SerializeField] private TutorialNpcProfilePreset m_AllyPreset;

	[Header("操作キー(InputSystem / Key.Noneで無効)")]
	[SerializeField] private Key m_InitEnemyKey;
	[SerializeField] private Key m_InitAllyKey;
	[SerializeField] private Key m_StealBallKey;
	[SerializeField] private Key m_PassToPlayerKey;
	[SerializeField] private Key m_ResetKey;

	private TutorialNpcController m_SubscribedNpc;

	private void OnEnable()
	{
		SubscribeNpcEvents();
	}

	private void OnDisable()
	{
		UnsubscribeNpcEvents();
	}

	private void Update()
	{
		Keyboard keyboard = Keyboard.current;
		if (keyboard == null)
		{
			return;
		}

		if (WasKeyPressed(keyboard, m_InitEnemyKey))
		{
			InitializeAsEnemy();
		}
		else if (WasKeyPressed(keyboard, m_InitAllyKey))
		{
			InitializeAsAlly();
		}
		else if (WasKeyPressed(keyboard, m_StealBallKey))
		{
			CommandSteal();
		}
		else if (WasKeyPressed(keyboard, m_PassToPlayerKey))
		{
			CommandPassToPlayer();
		}
		else if (WasKeyPressed(keyboard, m_ResetKey))
		{
			ResetNpcAndBall();
		}
	}

	/// <summary>
	/// 敵NPCとして初期化し、チュートリアルボールのスコープを検証対象プレイヤーへ設定します。
	/// </summary>
	[ContextMenu("1. Init As Enemy NPC")]
	public void InitializeAsEnemy()
	{
		InitializeNpcWithPreset(m_EnemyPreset, "Enemy");
	}

	/// <summary>
	/// 味方NPCとして初期化し、チュートリアルボールのスコープを検証対象プレイヤーへ設定します。
	/// </summary>
	[ContextMenu("2. Init As Ally NPC")]
	public void InitializeAsAlly()
	{
		InitializeNpcWithPreset(m_AllyPreset, "Ally");
	}

	/// <summary>
	/// 敵NPCにチュートリアルボールの奪取命令を出します。
	/// </summary>
	[ContextMenu("3. Command Steal Ball")]
	public void CommandSteal()
	{
		if (!ValidateServerContext() || m_Npc == null || m_TutorialBall == null)
		{
			return;
		}

		bool result = m_Npc.CommandStealBall(m_TutorialBall);
		Debug.Log($"[TutorialNpcDebugDriver] CommandStealBall 呼び出し結果: {result}", this);
	}

	/// <summary>
	/// 味方NPCから検証対象プレイヤーへの追尾パス返球命令を出します。
	/// </summary>
	[ContextMenu("4. Command Pass To Player")]
	public void CommandPassToPlayer()
	{
		if (!ValidateServerContext() || m_Npc == null)
		{
			return;
		}

		if (!TryResolveTargetPlayer(out NetworkObject playerObject, out _))
		{
			Debug.LogWarning("[TutorialNpcDebugDriver] 対象プレイヤーが見つかりません。", this);
			return;
		}

		bool result = m_Npc.CommandPassToPlayer(playerObject);
		Debug.Log($"[TutorialNpcDebugDriver] CommandPassToPlayer 呼び出し結果: {result} (Target={playerObject.name})", this);
	}

	/// <summary>
	/// NPCのアクション・スタン状態とボール位置を初期状態へ戻します。
	/// </summary>
	[ContextMenu("5. Reset NPC And Ball")]
	public void ResetNpcAndBall()
	{
		if (!ValidateServerContext())
		{
			return;
		}

		if (m_Npc != null)
		{
			m_Npc.ResetNpcActionState();
		}

		if (m_TutorialBall != null && m_TutorialBall.IsSpawned)
		{
			bool respawned = m_TutorialBall.RespawnAtInitialPosition();
			Debug.Log($"[TutorialNpcDebugDriver] リセット完了: BallRespawn={respawned}", this);
		}
		else
		{
			Debug.Log("[TutorialNpcDebugDriver] NPC状態をリセットしました(ボール未設定または未Spawn)。", this);
		}
	}

	private void InitializeNpcWithPreset(TutorialNpcProfilePreset preset, string label)
	{
		if (!ValidateServerContext() || m_Npc == null)
		{
			return;
		}

		if (preset == null)
		{
			Debug.LogError($"[TutorialNpcDebugDriver] {label}用 TutorialNpcProfilePreset が未設定です。", this);
			return;
		}

		if (!TryResolveTargetPlayer(out NetworkObject playerObject, out PlayerNetworkProfile playerProfile))
		{
			Debug.LogWarning("[TutorialNpcDebugDriver] 検証対象プレイヤーが見つかりません。", this);
			return;
		}

		if (!m_Npc.IsSpawned)
		{
			Debug.LogWarning("[TutorialNpcDebugDriver] NPCがまだNetworkSpawnされていません。", this);
			return;
		}

		if (m_TutorialBall != null)
		{
			TutorialScope ballScope = m_TutorialBall.GetComponent<TutorialScope>();
			if (ballScope != null)
			{
				ballScope.ConfigureScope(playerObject.OwnerClientId);
			}
			else
			{
				Debug.LogWarning("[TutorialNpcDebugDriver] チュートリアルボールに TutorialScope がアタッチされていません。", m_TutorialBall);
			}
		}

		SubscribeNpcEvents();
		m_Npc.InitializeNpc(playerObject.OwnerClientId, playerProfile.Team, preset);
		m_Npc.SetLookTarget(playerObject.transform);

		Debug.Log(
			$"[TutorialNpcDebugDriver] {label} NPC初期化完了: " +
			$"AssignedClientId={playerObject.OwnerClientId}, PlayerTeam={playerProfile.Team}, NpcTeam={m_Npc.Team}, Role={m_Npc.Role}",
			this);
	}

	private bool ValidateServerContext()
	{
		NetworkManager networkManager = NetworkManager.Singleton;
		if (networkManager == null || !networkManager.IsListening)
		{
			Debug.LogWarning("[TutorialNpcDebugDriver] NetworkManagerが起動していません(Hostで起動して検証してください)。", this);
			return false;
		}

		if (!networkManager.IsServer)
		{
			Debug.LogWarning("[TutorialNpcDebugDriver] 検証命令はHost(Server)側で実行してください。", this);
			return false;
		}

		return true;
	}

	private static bool TryResolveTargetPlayer(out NetworkObject playerObject, out PlayerNetworkProfile playerProfile)
	{
		playerObject = null;
		playerProfile = null;

		NetworkManager networkManager = NetworkManager.Singleton;
		if (networkManager == null)
		{
			return false;
		}

		// Host自身のPlayerObjectを優先して使用します。
		NetworkObject localPlayer = networkManager.LocalClient != null ? networkManager.LocalClient.PlayerObject : null;
		if (localPlayer != null && localPlayer.TryGetComponent(out PlayerNetworkProfile localProfile))
		{
			playerObject = localPlayer;
			playerProfile = localProfile;
			return true;
		}

		// 観戦専用ホスト等の場合は、最初に見つかった接続プレイヤーを使用します。
		for (int i = 0; i < networkManager.ConnectedClientsList.Count; i++)
		{
			NetworkObject candidate = networkManager.ConnectedClientsList[i].PlayerObject;
			if (candidate != null && candidate.TryGetComponent(out PlayerNetworkProfile candidateProfile))
			{
				playerObject = candidate;
				playerProfile = candidateProfile;
				return true;
			}
		}

		return false;
	}

	private static bool WasKeyPressed(Keyboard keyboard, Key key)
	{
		return key != Key.None && keyboard[key].wasPressedThisFrame;
	}

	private void SubscribeNpcEvents()
	{
		if (m_SubscribedNpc == m_Npc)
		{
			return;
		}

		UnsubscribeNpcEvents();
		m_SubscribedNpc = m_Npc;
		if (m_SubscribedNpc == null)
		{
			return;
		}

		m_SubscribedNpc.BallAcquired += HandleBallAcquired;
		m_SubscribedNpc.BallStolenFromNpc += HandleBallStolenFromNpc;
		m_SubscribedNpc.PassDispatched += HandlePassDispatched;
		m_SubscribedNpc.StunStarted += HandleStunStarted;
	}

	private void UnsubscribeNpcEvents()
	{
		if (m_SubscribedNpc == null)
		{
			return;
		}

		m_SubscribedNpc.BallAcquired -= HandleBallAcquired;
		m_SubscribedNpc.BallStolenFromNpc -= HandleBallStolenFromNpc;
		m_SubscribedNpc.PassDispatched -= HandlePassDispatched;
		m_SubscribedNpc.StunStarted -= HandleStunStarted;
		m_SubscribedNpc = null;
	}

	private void HandleBallAcquired(TutorialNpcController npc, BallController ball)
	{
		Debug.Log($"[TutorialNpcDebugDriver][Event] BallAcquired: NPC={npc.name}, Role={npc.Role}, Ball={(ball != null ? ball.name : "null")}", this);
	}

	private void HandleBallStolenFromNpc(TutorialNpcController npc, ulong stealerClientId)
	{
		Debug.Log($"[TutorialNpcDebugDriver][Event] BallStolenFromNpc: NPC={npc.name}, StealerClientId={stealerClientId}", this);
	}

	private void HandlePassDispatched(TutorialNpcController npc, NetworkObject targetPlayer)
	{
		Debug.Log($"[TutorialNpcDebugDriver][Event] PassDispatched: NPC={npc.name}, Target={(targetPlayer != null ? targetPlayer.name : "null")}", this);
	}

	private void HandleStunStarted(TutorialNpcController npc, float duration)
	{
		Debug.Log($"[TutorialNpcDebugDriver][Event] StunStarted: NPC={npc.name}, Duration={duration:F2}s", this);
	}
}
