using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

/// <summary>
/// ロビー画面での参加者管理・チーム分けデータ同期・ゲーム開始制御を担当する通信層クラス。
/// UIコンポーネントを直接操作せず、イベントおよびAPIを通じてUI層へ状態を提供します。
/// </summary>
public class LobbyManager : NetworkBehaviour
{
	[Header("シーン設定")]
	[FormerlySerializedAs("gameSceneName")]
	[SerializeField] private string m_GameSceneName;
	[SerializeField] private string m_LevelDesignSceneName;
	[FormerlySerializedAs("titleSceneName")]
	[SerializeField] private string m_TitleSceneName;
	// 旧Scene設定との互換用。チュートリアルはGameScene内で実行するため遷移先には使いません。
	[SerializeField, HideInInspector] private string m_TutorialSceneName;

	[Header("外見設定")]
	[SerializeField] private PlayerAppearanceCatalog m_AppearanceCatalog;

	[Header("人数設定")]
	[FormerlySerializedAs("defaultRequiredPlayers")]
	[SerializeField] private int m_DefaultRequiredPlayers;

	[Header("切断通知設定")]
	// 想定設定値: 3.0f (ホスト切断通知を表示してから自動でタイトル画面へ遷移するまでの秒数)
	[SerializeField] private float m_DisconnectReturnDelay;

	// 各チームの最大人数(2vs2)
	private const int m_MaxTeamMembers = 2;
	private const int m_MaxPlayerNameLength = 12;
	private const int m_MaxPlayerNameBytes = 60;

	public static int MaxTeamMembers { get => m_MaxTeamMembers; }
	public static int MaxPlayerNameLength { get => m_MaxPlayerNameLength; }
	public static int MaxPlayerNameBytes { get => m_MaxPlayerNameBytes; }

	// ロビーデータや開始条件が変化した際に発火するイベント
	public event Action OnLobbyDataChanged;

	// ゲームシーンへの遷移準備を開始・取り消した際に発火するイベント
	public event Action OnGameSceneLoadStarted;
	public event Action OnGameSceneLoadCancelled;

	// ホストとの接続が切断された際に発火するイベント
	public event Action OnDisconnectedFromHost;

	private int m_CurrentRequiredPlayers;
	// 現在選択されている遷移先がレベルデザインシーンかどうか
	private bool m_UseLevelDesignScene;
	private bool m_IsGameStarting;
	private bool m_IsLoadingPanelRequested;
	private bool m_HasGameSceneLoadStarted;
	private bool m_SkipTutorial;

	public bool SkipTutorial
	{
		get => m_SkipTutorial;
		set => m_SkipTutorial = value;
	}

	public string TutorialSceneName { get => m_TutorialSceneName; }
	private bool m_IsHandlingDisconnect;
	private string m_CachedHostIp = "127.0.0.1";
	private Coroutine m_DisconnectCoroutine;

	// 参加者情報のネットワーク同期リスト
	private readonly NetworkList<LobbyPlayerData> m_LobbyPlayers = new NetworkList<LobbyPlayerData>();
	private readonly List<LobbyPlayerData> m_SelectionStatsBuffer = new List<LobbyPlayerData>(4);

	public NetworkList<LobbyPlayerData> LobbyPlayers { get => m_LobbyPlayers; }
	public int ConnectedPlayerCount { get => m_LobbyPlayers.Count; }
	public int RequiredPlayerCount { get => m_CurrentRequiredPlayers; }
	public bool UseLevelDesignScene { get => m_UseLevelDesignScene; }
	public bool IsGameStarting { get => m_IsGameStarting; }
	public string HostIpAddress { get => m_CachedHostIp; }

	public string TargetSceneName
	{
		get => m_UseLevelDesignScene
			? (!string.IsNullOrEmpty(m_LevelDesignSceneName) ? m_LevelDesignSceneName : "未設定(LevelDesign)")
			: (!string.IsNullOrEmpty(m_GameSceneName) ? m_GameSceneName : "未設定(GameScene)");
	}

	private void Awake()
	{
		m_CurrentRequiredPlayers = m_DefaultRequiredPlayers > 0 ? m_DefaultRequiredPlayers : 4;
	}

	public override void OnNetworkSpawn()
	{
		EnsureSessionDataStore();

		m_LobbyPlayers.OnListChanged += HandleLobbyPlayersChanged;

		if (IsServer)
		{
			TutorialManager.ClearQueuedMatch();
			NetworkManager.Singleton.OnClientConnectedCallback += HandleClientConnected;
			NetworkManager.Singleton.OnClientDisconnectCallback += HandleClientDisconnected;

			m_CachedHostIp = GetLocalIPv4Address();

			// タイトルシーン等で既に接続済みの全クライアントをロビーリストへ初期登録
			IReadOnlyList<ulong> connectedIds = NetworkManager.Singleton.ConnectedClientsIds;
			for (int i = 0; i < connectedIds.Count; i++)
			{
				ulong clientId = connectedIds[i];

				// 観戦専用ホスト(非プレイヤーホスト)の場合はホスト端末自身を除外
				if (clientId == NetworkManager.ServerClientId && !NetworkConnectManager.IsPlayerHost)
				{
					continue;
				}

				AddPlayer(clientId);
			}
		}

		// クライアント側でサーバーが切断された場合の検知
		NetworkManager.Singleton.OnClientDisconnectCallback += HandleServerDisconnect;

		if (NetworkManager.Singleton.SceneManager != null)
		{
			NetworkManager.Singleton.SceneManager.OnSceneEvent += HandleSceneEvent;
		}

		NotifyDataChanged();

		// ローカル端末に保存されている設定キャッシュをサーバーへ自動送信・適用
		ApplyLocalCachedProfile();
	}

	public override void OnNetworkDespawn()
	{
		m_LobbyPlayers.OnListChanged -= HandleLobbyPlayersChanged;

		if (NetworkManager.Singleton != null)
		{
			if (NetworkManager.Singleton.SceneManager != null)
			{
				NetworkManager.Singleton.SceneManager.OnSceneEvent -= HandleSceneEvent;
			}

			if (IsServer)
			{
				NetworkManager.Singleton.OnClientConnectedCallback -= HandleClientConnected;
				NetworkManager.Singleton.OnClientDisconnectCallback -= HandleClientDisconnected;
			}
		}
	}

	public override void OnDestroy()
	{
		if (NetworkManager.Singleton != null)
		{
			NetworkManager.Singleton.OnClientDisconnectCallback -= HandleServerDisconnect;
		}

		if (m_DisconnectCoroutine != null)
		{
			StopCoroutine(m_DisconnectCoroutine);
			m_DisconnectCoroutine = null;
		}

		base.OnDestroy();
	}

	private void EnsureSessionDataStore()
	{
		if (IsServer && SessionPlayerDataStore.Instance == null)
		{
			var storeObj = new GameObject("SessionPlayerDataStore");
			storeObj.AddComponent<SessionPlayerDataStore>();
		}
	}

	private void HandleLobbyPlayersChanged(NetworkListEvent<LobbyPlayerData> changeEvent)
	{
		if (NetworkManager.Singleton != null &&
			changeEvent.Value.ClientId == NetworkManager.Singleton.LocalClientId)
		{
			bool shouldSyncFromServer =
				changeEvent.Type == NetworkListEvent<LobbyPlayerData>.EventType.Value ||
				(changeEvent.Type == NetworkListEvent<LobbyPlayerData>.EventType.Add &&
				 changeEvent.Value.Team != ETeamType.None);

			if (shouldSyncFromServer)
			{
				ETeamType syncedTeam = changeEvent.Value.Team;
				NetworkConnectManager.SetSpectatorClientState(syncedTeam == ETeamType.Spectator);
				LocalPlayerProfilePreferences.SetAssignedTeam(syncedTeam);
			}
		}

		NotifyDataChanged();
	}

	private void HandleClientConnected(ulong clientId)
	{
		if (clientId == NetworkManager.ServerClientId && !NetworkConnectManager.IsPlayerHost)
		{
			return;
		}

		AddPlayer(clientId);
		NotifyDataChanged();
	}

	private void HandleClientDisconnected(ulong clientId)
	{
		RemovePlayer(clientId);
		NotifyDataChanged();
	}

	private void AddPlayer(ulong clientId)
	{
		if (!IsServer)
		{
			return;
		}

		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].ClientId == clientId)
			{
				return;
			}
		}

		LobbyPlayerData initialData;
		if (SessionPlayerDataStore.Instance != null)
		{
			initialData = SessionPlayerDataStore.Instance.GetOrCreatePlayerData(clientId);
		}
		else
		{
			FixedString64Bytes defaultName = $"Player {clientId}";
			initialData = new LobbyPlayerData(clientId, defaultName);
		}

		initialData.HighlightColor = ResolveTeamHighlightColor(initialData.Team);
		m_LobbyPlayers.Add(initialData);
	}

	private void RemovePlayer(ulong clientId)
	{
		if (!IsServer)
		{
			return;
		}

		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].ClientId == clientId)
			{
				m_LobbyPlayers.RemoveAt(i);
				break;
			}
		}
	}

	private void HandleServerDisconnect(ulong clientId)
	{
		if (m_IsHandlingDisconnect || m_HasGameSceneLoadStarted)
		{
			return;
		}

		if (!IsServer &&
			NetworkManager.Singleton != null &&
			(clientId == NetworkManager.Singleton.LocalClientId || clientId == NetworkManager.ServerClientId))
		{
			MenuButtonSound.CancelRemoteTransition();
			m_IsHandlingDisconnect = true;

			if (OnDisconnectedFromHost != null)
			{
				OnDisconnectedFromHost.Invoke();
				m_DisconnectCoroutine = StartCoroutine(DisconnectReturnRoutine());
			}
			else
			{
				ReturnToTitleScene();
			}
		}
	}

	private IEnumerator DisconnectReturnRoutine()
	{
		float delay = m_DisconnectReturnDelay > 0f ? m_DisconnectReturnDelay : 3.0f;
		yield return new WaitForSecondsRealtime(delay);

		if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
		{
			NetworkManager.Singleton.Shutdown();
		}

		MatchManager.ResetDebugModeFlags();
		ReturnToTitleScene();
	}

	private void NotifyDataChanged()
	{
		OnLobbyDataChanged?.Invoke();
	}

	/// <summary>
	/// ローカル端末の保存設定(PlayerPrefs)を読み込み、サーバーへ一括送信して反映させます。
	/// </summary>
	public void ApplyLocalCachedProfile()
	{
		if (NetworkManager.Singleton == null)
		{
			return;
		}

		// 観戦専用ホスト端末(非プレイヤーホスト)の場合はプレイヤープロファイルを適用しない
		if (IsServer && !NetworkConnectManager.IsPlayerHost)
		{
			return;
		}

		ulong localClientId = NetworkManager.Singleton.LocalClientId;
		ECharacterType charType = LocalPlayerProfilePreferences.GetCharacterType();
		ETeamType assignedTeam = NetworkConnectManager.IsSpectatorClient
			? ETeamType.Spectator
			: LocalPlayerProfilePreferences.GetAssignedTeam();
		EHighlightColor highlightColor = ResolveTeamHighlightColor(assignedTeam);

		RequestUpdateCachedAppearanceServerRpc(localClientId, charType, highlightColor, assignedTeam);
	}

	private void HandleSceneEvent(SceneEvent sceneEvent)
	{
		if (sceneEvent == null)
		{
			return;
		}

		// シーンロード開始イベントを検知(ホスト・クライアント双方で受信)
		if (sceneEvent.SceneEventType == SceneEventType.Load)
		{
			string sceneName = sceneEvent.SceneName;
			if (sceneName == m_GameSceneName || sceneName == m_LevelDesignSceneName)
			{
				m_HasGameSceneLoadStarted = true;
				MenuButtonSound.NotifySceneExit();
				NotifyGameSceneLoadStarted();
			}
		}
	}

	private void NotifyGameSceneLoadStarted()
	{
		m_IsGameStarting = true;
		if (m_IsLoadingPanelRequested)
		{
			return;
		}
		m_IsLoadingPanelRequested = true;
		OnGameSceneLoadStarted?.Invoke();
	}

	[Rpc(SendTo.Everyone)]
	private void NotifyGameSceneLoadStartedRpc(bool loading)
	{
		if (loading)
		{
			NotifyGameSceneLoadStarted();
		}
		else
		{
			CancelGameAudioTransition();
		}
	}

	/// <summary>
	/// プレイヤーネームが有効な形式(1文字以上、最大文字数以内、UTF-8バイト数上限以内、空白のみでない)かを判定します。
	/// </summary>
	public static bool IsValidPlayerName(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return false;
		}

		string trimmed = name.Trim();
		if (trimmed.Length < 1 || trimmed.Length > m_MaxPlayerNameLength)
		{
			return false;
		}

		return System.Text.Encoding.UTF8.GetByteCount(trimmed) <= m_MaxPlayerNameBytes;
	}

	// --- 外部公開API (UIControllerから呼び出し) ---

	public void SetPlayerName(string newName)
	{
		if (NetworkManager.Singleton == null)
		{
			return;
		}

		string trimmed = newName != null ? newName.Trim() : string.Empty;
		if (!IsValidPlayerName(trimmed))
		{
			// 不正な入力の場合はUI側を元の正常値に戻すため再通知
			NotifyDataChanged();
			return;
		}

		RequestUpdatePlayerNameServerRpc(NetworkManager.Singleton.LocalClientId, trimmed);
	}

	public void JoinTeam(ETeamType team)
	{
		if (NetworkManager.Singleton == null)
		{
			return;
		}

		RequestJoinTeamServerRpc(NetworkManager.Singleton.LocalClientId, team);
	}

	public void LeaveTeam()
	{
		if (NetworkManager.Singleton == null)
		{
			return;
		}

		RequestLeaveTeamServerRpc(NetworkManager.Singleton.LocalClientId);
	}

	/// <summary>
	/// 指定したキャラクターモデル種別(男/女)をローカルプレイヤーに設定します。
	/// </summary>
	public void SetCharacterType(ECharacterType characterType)
	{
		if (!TryGetLocalPlayerData(out var localPlayer) || localPlayer.IsReady || NetworkManager.Singleton == null)
		{
			return;
		}

		LocalPlayerProfilePreferences.SetCharacterType(characterType);
		RequestUpdateCharacterTypeServerRpc(NetworkManager.Singleton.LocalClientId, characterType);
	}

	/// <summary>
	/// 指定したカラーをローカルプレイヤーに設定します(チーム固定カラー仕様時は所属チームの色を適用します)。
	/// </summary>
	public void SetHighlightColor(EHighlightColor highlightColor)
	{
		if (!TryGetLocalPlayerData(out var localPlayer) || localPlayer.IsReady || NetworkManager.Singleton == null)
		{
			return;
		}

		EHighlightColor fixedColor = ResolveTeamHighlightColor(localPlayer.Team);
		LocalPlayerProfilePreferences.SetHighlightColor(fixedColor);
		RequestUpdateHighlightColorServerRpc(NetworkManager.Singleton.LocalClientId, fixedColor);
	}

	public void ToggleReady()
	{
		if (!TryGetLocalPlayerData(out var localPlayer) || NetworkManager.Singleton == null)
		{
			return;
		}

		if (localPlayer.Team == ETeamType.None)
		{
			return;
		}

		// プレイヤーネームが不正な場合はReady状態への移行をブロック
		if (!IsValidPlayerName(localPlayer.PlayerName.ToString()))
		{
			return;
		}

		RequestToggleReadyServerRpc(NetworkManager.Singleton.LocalClientId);
	}

	public void CycleMinPlayersDebug()
	{
		if (!IsServer)
		{
			return;
		}

		if (m_CurrentRequiredPlayers == 4)
		{
			m_CurrentRequiredPlayers = 2;
		}
		else if (m_CurrentRequiredPlayers == 2)
		{
			m_CurrentRequiredPlayers = 1;
		}
		else
		{
			m_CurrentRequiredPlayers = 4;
		}

		NotifyDataChanged();
	}

	public void ToggleTargetSceneDebug()
	{
		if (!IsServer)
		{
			return;
		}

		m_UseLevelDesignScene = !m_UseLevelDesignScene;
		NotifyDataChanged();
	}

	public void ForceStartGameDebug() => StartGameFromButton(transform, true);

	public void StartGame() => StartGameFromButton(transform, false);

	internal void StartGameFromButton(Transform origin, bool force)
	{
		if (!IsServer || !IsSpawned || m_IsGameStarting) return;
		MenuButtonSound.RunSharedClick(this, origin, () =>
		{
			if (!IsServer || !IsSpawned)
			{
				CancelGameAudioTransition();
				return;
			}
			m_IsGameStarting = true;
			if (force) AutoAssignUnseatedPlayers();
			StartGameTransition();
		});
	}

	private void CancelGameAudioTransition()
	{
		m_IsGameStarting = false;
		m_HasGameSceneLoadStarted = false;
		if (m_IsLoadingPanelRequested)
		{
			m_IsLoadingPanelRequested = false;
			OnGameSceneLoadCancelled?.Invoke();
		}
	}

	public void LeaveLobby()
	{
		m_IsHandlingDisconnect = true;

		if (NetworkManager.Singleton != null)
		{
			NetworkManager.Singleton.Shutdown();
		}

		MatchManager.ResetDebugModeFlags();
		ReturnToTitleScene();
	}

	public bool TryGetLocalPlayerData(out LobbyPlayerData playerData)
	{
		if (NetworkManager.Singleton != null)
		{
			ulong localId = NetworkManager.Singleton.LocalClientId;
			for (int i = 0; i < m_LobbyPlayers.Count; i++)
			{
				if (m_LobbyPlayers[i].ClientId == localId)
				{
					playerData = m_LobbyPlayers[i];
					return true;
				}
			}
		}

		playerData = default;
		return false;
	}

	public bool CheckCanStartGame(out string statusMessage)
	{
		int matchPlayerCount = 0;
		bool allSeated = true;
		bool allReady = true;
		bool allNamesValid = true;

		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			var p = m_LobbyPlayers[i];
			// 観戦者(Spectator)は試合参加人数やReady判定から除外
			if (p.Team == ETeamType.Spectator)
			{
				continue;
			}

			matchPlayerCount++;
			if (p.Team == ETeamType.None)
			{
				allSeated = false;
			}
			if (!p.IsReady)
			{
				allReady = false;
			}
			if (!IsValidPlayerName(p.PlayerName.ToString()))
			{
				allNamesValid = false;
			}
		}

		if (!IsServer)
		{
			statusMessage = "ホストのゲーム開始を待機しています...";
			return false;
		}

		bool canStart = (matchPlayerCount >= m_CurrentRequiredPlayers) && allSeated && allReady && allNamesValid;

		if (canStart)
		{
			statusMessage = "全員の準備が完了しました: ゲーム開始ボタンを押してください";
		}
		else if (matchPlayerCount < m_CurrentRequiredPlayers)
		{
			statusMessage = $"待機中: あと {m_CurrentRequiredPlayers - matchPlayerCount} 台の接続が必要です";
		}
		else if (!allNamesValid)
		{
			statusMessage = "プレイヤー名が未入力または不正なプレイヤーがいます";
		}
		else if (!allSeated)
		{
			statusMessage = "チーム未所属のプレイヤーがいます";
		}
		else
		{
			statusMessage = "全員のReady完了を待機しています...";
		}

		return canStart;
	}

	private bool IsTeamFull(ETeamType team)
	{
		if (team == ETeamType.None)
		{
			return false;
		}

		int count = 0;
		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].Team == team)
			{
				count++;
			}
		}

		return count >= m_MaxTeamMembers;
	}

	// --- RPC通信処理 ---

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void RequestJoinTeamServerRpc(ulong clientId, ETeamType targetTeam)
	{
		if (targetTeam == ETeamType.None)
		{
			return;
		}

		if (targetTeam != ETeamType.Spectator)
		{
			int count = 0;
			for (int i = 0; i < m_LobbyPlayers.Count; i++)
			{
				if (m_LobbyPlayers[i].Team == targetTeam)
				{
					count++;
				}
			}

			if (count >= m_MaxTeamMembers)
			{
				Debug.LogWarning($"[LobbyManager] {targetTeam} は満員です (最大 {m_MaxTeamMembers} 名)。");
				return;
			}
		}

		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].ClientId == clientId)
			{
				var data = m_LobbyPlayers[i];
				data.Team = targetTeam;
				data.HighlightColor = ResolveTeamHighlightColor(targetTeam);
				// 観戦者の場合は最初からReady状態として扱う
				data.IsReady = (targetTeam == ETeamType.Spectator);
				if (SessionPlayerDataStore.Instance != null)
				{
					data = SessionPlayerDataStore.Instance.NormalizeDefaultPlayerName(data);
				}
				m_LobbyPlayers[i] = data;
				SessionPlayerDataStore.Instance?.SavePlayerData(data);
				break;
			}
		}
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void RequestLeaveTeamServerRpc(ulong clientId)
	{
		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].ClientId == clientId)
			{
				var data = m_LobbyPlayers[i];
				data.Team = ETeamType.None;
				data.IsReady = false;
				m_LobbyPlayers[i] = data;

				SessionPlayerDataStore.Instance?.UnseatPlayer(clientId);
				break;
			}
		}
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void RequestUpdateCachedAppearanceServerRpc(
		ulong clientId,
		ECharacterType charType,
		EHighlightColor highlightColor,
		ETeamType assignedTeam)
	{
		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].ClientId == clientId)
			{
				var data = m_LobbyPlayers[i];
				// 観戦者指定が送られてきた場合は、仮に自動割り当て等で別チームになっていても確実に観戦者へ更新
				if (assignedTeam == ETeamType.Spectator)
				{
					data.CharacterType = charType;
					data.Team = ETeamType.Spectator;
					data.HighlightColor = ResolveTeamHighlightColor(ETeamType.Spectator);
					data.IsReady = true;
					if (SessionPlayerDataStore.Instance != null)
					{
						data = SessionPlayerDataStore.Instance.NormalizeDefaultPlayerName(data);
					}
					m_LobbyPlayers[i] = data;
					break;
				}

				if (data.IsReady)
				{
					return;
				}

				data.CharacterType = charType;

				if (data.Team == ETeamType.None && assignedTeam != ETeamType.None && !IsTeamFull(assignedTeam))
				{
					data.Team = assignedTeam;
				}

				data.HighlightColor = ResolveTeamHighlightColor(data.Team);

				if (SessionPlayerDataStore.Instance != null)
				{
					data = SessionPlayerDataStore.Instance.NormalizeDefaultPlayerName(data);
				}
				m_LobbyPlayers[i] = data;
				SessionPlayerDataStore.Instance?.SavePlayerData(data);
				break;
			}
		}
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void RequestUpdatePlayerNameServerRpc(ulong clientId, FixedString64Bytes newName)
	{
		string nameStr = newName.ToString().Trim();
		if (!IsValidPlayerName(nameStr))
		{
			return;
		}

		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].ClientId == clientId)
			{
				var data = m_LobbyPlayers[i];
				if (data.IsReady)
				{
					return;
				}

				data.PlayerName = nameStr;
				m_LobbyPlayers[i] = data;
				SessionPlayerDataStore.Instance?.SavePlayerData(data);
				break;
			}
		}
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void RequestUpdateCharacterTypeServerRpc(ulong clientId, ECharacterType characterType)
	{
		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].ClientId == clientId)
			{
				var data = m_LobbyPlayers[i];
				if (data.IsReady)
				{
					return;
				}

				data.CharacterType = characterType;
				m_LobbyPlayers[i] = data;
				SessionPlayerDataStore.Instance?.SavePlayerData(data);
				break;
			}
		}
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void RequestUpdateHighlightColorServerRpc(ulong clientId, EHighlightColor highlightColor)
	{
		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].ClientId == clientId)
			{
				var data = m_LobbyPlayers[i];
				if (data.IsReady)
				{
					return;
				}

				data.HighlightColor = ResolveTeamHighlightColor(data.Team);
				m_LobbyPlayers[i] = data;
				SessionPlayerDataStore.Instance?.SavePlayerData(data);
				break;
			}
		}
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void RequestToggleReadyServerRpc(ulong clientId)
	{
		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].ClientId == clientId)
			{
				var data = m_LobbyPlayers[i];
				if (data.Team == ETeamType.None)
				{
					return;
				}

				data.IsReady = !data.IsReady;
				m_LobbyPlayers[i] = data;

				SessionPlayerDataStore.Instance?.SavePlayerData(data);
				break;
			}
		}
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	public void SwapPlayersServerRpc(ulong clientA, ulong clientB, RpcParams rpcParams = default)
	{
		if (rpcParams.Receive.SenderClientId != NetworkManager.ServerClientId)
		{
			Debug.LogWarning("[LobbyManager] SwapPlayersはHostのみ実行可能です。");
			return;
		}

		int indexA = -1;
		int indexB = -1;

		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].ClientId == clientA)
			{
				indexA = i;
			}
			if (m_LobbyPlayers[i].ClientId == clientB)
			{
				indexB = i;
			}
		}

		if (indexA >= 0 && indexB >= 0)
		{
			var dataA = m_LobbyPlayers[indexA];
			var dataB = m_LobbyPlayers[indexB];

			var tempTeam = dataA.Team;
			dataA.Team = dataB.Team;
			dataB.Team = tempTeam;

			dataA.IsReady = false;
			dataB.IsReady = false;

			m_LobbyPlayers[indexA] = dataA;
			m_LobbyPlayers[indexB] = dataB;

			SessionPlayerDataStore.Instance?.SavePlayerData(dataA);
			SessionPlayerDataStore.Instance?.SavePlayerData(dataB);
		}
	}

	private void AutoAssignUnseatedPlayers()
	{
		int redCount = 0;
		int blueCount = 0;
		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			if (m_LobbyPlayers[i].Team == ETeamType.Red)
			{
				redCount++;
			}
			if (m_LobbyPlayers[i].Team == ETeamType.Blue)
			{
				blueCount++;
			}
		}

		for (int i = 0; i < m_LobbyPlayers.Count; i++)
		{
			// 観戦者(Spectator)は自動割り当て対象外
			if (m_LobbyPlayers[i].Team == ETeamType.None)
			{
				var data = m_LobbyPlayers[i];
				if (redCount <= blueCount && redCount < m_MaxTeamMembers)
				{
					data.Team = ETeamType.Red;
					redCount++;
				}
				else
				{
					data.Team = ETeamType.Blue;
					blueCount++;
				}
				data.IsReady = true;
				m_LobbyPlayers[i] = data;

				SessionPlayerDataStore.Instance?.SavePlayerData(data);
			}
		}
	}

	private void StartGameTransition()
	{
		if (SessionPlayerDataStore.Instance != null)
		{
			for (int i = 0; i < m_LobbyPlayers.Count; i++)
			{
				SessionPlayerDataStore.Instance.SavePlayerData(m_LobbyPlayers[i]);
			}
		}

		string targetScene = m_UseLevelDesignScene ? m_LevelDesignSceneName : m_GameSceneName;
		bool tutorialEnabled = !m_UseLevelDesignScene && !m_SkipTutorial;

		if (!string.IsNullOrEmpty(targetScene))
		{
			m_SelectionStatsBuffer.Clear();
			for (int i = 0; i < m_LobbyPlayers.Count; i++)
			{
				m_SelectionStatsBuffer.Add(m_LobbyPlayers[i]);
			}
			ExhibitionStatsStore.RecordLobbySelections(m_SelectionStatsBuffer);

			// 既存のロード画面を音声終了処理とシーンロードより先に表示します。
			NotifyGameSceneLoadStartedRpc(true);
			StartCoroutine(LoadGameSceneAfterLoadingPanel(targetScene, tutorialEnabled));
		}
		else
		{
			CancelGameAudioTransition();
			Debug.LogWarning("[LobbyManager] 遷移先シーン名が設定されていません。");
		}
	}

	private IEnumerator LoadGameSceneAfterLoadingPanel(string targetScene, bool tutorialEnabled)
	{
		// 音声の待機時間が0秒でも、ホストのロード画面を描画する機会を設けます。
		yield return null;
		if (!IsSpawned || !IsServer || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening)
		{
			CancelGameAudioTransition();
			yield break;
		}

		TutorialManager.QueueNextMatch(targetScene, tutorialEnabled);
		NetworkSceneTimeoutController.LoadNetworkScene(targetScene, LoadSceneMode.Single, status =>
		{
			if (status == SceneEventProgressStatus.Started)
			{
				return;
			}
			TutorialManager.ClearQueuedMatch();
			if (this == null)
			{
				return;
			}
			if (IsSpawned && IsServer && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
			{
				NotifyGameSceneLoadStartedRpc(false);
			}
			else
			{
				CancelGameAudioTransition();
			}
			Debug.LogWarning($"[LobbyManager] シーン遷移に失敗しました: {status}");
		});
	}

	private void ReturnToTitleScene()
	{
		if (!string.IsNullOrEmpty(m_TitleSceneName))
		{
			SceneManager.LoadScene(m_TitleSceneName);
			MenuButtonSound.NotifySceneExit();
		}
	}

	private EHighlightColor ResolveTeamHighlightColor(ETeamType team)
	{
		if (m_AppearanceCatalog != null)
		{
			return m_AppearanceCatalog.GetTeamBodyColor(team);
		}

		return team switch
		{
			ETeamType.Red => EHighlightColor.Red,
			ETeamType.Blue => EHighlightColor.Blue,
			_ => EHighlightColor.Black,
		};
	}

	public static string GetLocalIPv4Address()
	{
		try
		{
			string fallbackIp = null;

			// 稼働中のネットワークインターフェースを検索
			foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
			{
				// 有効(Up)かつループバックやトンネルでないものを対象
				if (ni.OperationalStatus != OperationalStatus.Up ||
					ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
					ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
				{
					continue;
				}

				// 仮想アダプタ名(WSL, VirtualBox, vEthernet, Hyper-V, VMwareなど)を除外
				string name = ni.Name.ToLower();
				string desc = ni.Description.ToLower();
				if (name.Contains("vethernet") || name.Contains("wsl") || name.Contains("virtual") ||
					desc.Contains("virtual") || name.Contains("hyper-v") || desc.Contains("hyper-v") || desc.Contains("vmware"))
				{
					continue;
				}

				IPInterfaceProperties props = ni.GetIPProperties();
				foreach (UnicastIPAddressInformation addr in props.UnicastAddresses)
				{
					if (addr.Address.AddressFamily == AddressFamily.InterNetwork)
					{
						// 有線LAN(Ethernet)を優先で返却
						if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
						{
							return addr.Address.ToString();
						}

						// Wi-Fiなどの他の有効なアダプタは候補として保持
						if (fallbackIp == null)
						{
							fallbackIp = addr.Address.ToString();
						}
					}
				}
			}

			if (!string.IsNullOrEmpty(fallbackIp))
			{
				return fallbackIp;
			}

			// フォールバック: Dns.GetHostEntry で取得
			IPHostEntry host = Dns.GetHostEntry(Dns.GetHostName());
			foreach (IPAddress ip in host.AddressList)
			{
				if (ip.AddressFamily == AddressFamily.InterNetwork)
				{
					return ip.ToString();
				}
			}
		}
		catch (Exception ex)
		{
			Debug.LogWarning($"[LobbyManager] ローカルIP取得エラー: {ex.Message}");
		}

		return "127.0.0.1";
	}
}
