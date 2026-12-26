using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// チュートリアル用NPCおよびチュートリアル用ボールに担当プレイヤーのスコープを付与するコンポーネント。
/// NGOの可視性制御(CheckObjectVisibility)と、Host端末およびゲームプレイ判定側のスコープ一致検証を共通提供します。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class TutorialScope : NetworkBehaviour
{
	private static readonly List<TutorialScope> m_ActiveScopes = new List<TutorialScope>(16);

	private readonly NetworkVariable<bool> m_IsScoped = new NetworkVariable<bool>(
		false,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Server);

	private readonly NetworkVariable<ulong> m_AssignedClientId = new NetworkVariable<ulong>(
		0,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Server);

	private bool m_HasPendingScope;
	private ulong m_PendingAssignedClientId;
	private BallController m_CachedBall;

	/// <summary>
	/// スコープ隔離が有効かどうかを取得します。
	/// </summary>
	public bool IsScoped => m_IsScoped.Value || (!IsSpawned && m_HasPendingScope);

	/// <summary>
	/// このオブジェクトを担当するプレイヤーのClientIdを取得します。
	/// </summary>
	public ulong AssignedClientId => IsSpawned ? m_AssignedClientId.Value : m_PendingAssignedClientId;

	private void Awake()
	{
		m_CachedBall = GetComponent<BallController>();
	}

	private void OnEnable()
	{
		if (!m_ActiveScopes.Contains(this))
		{
			m_ActiveScopes.Add(this);
		}
	}

	private void OnDisable()
	{
		m_ActiveScopes.Remove(this);
	}

	public override void OnNetworkSpawn()
	{
		if (IsServer)
		{
			NetworkObject.CheckObjectVisibility = IsClientVisible;

			if (m_HasPendingScope)
			{
				m_AssignedClientId.Value = m_PendingAssignedClientId;
				m_IsScoped.Value = true;
			}

			RefreshVisibility();
		}
	}

	public override void OnNetworkDespawn()
	{
		if (NetworkObject != null && NetworkObject.CheckObjectVisibility == IsClientVisible)
		{
			NetworkObject.CheckObjectVisibility = null;
		}

		m_HasPendingScope = false;
	}

	/// <summary>
	/// サーバー側で担当プレイヤーのClientIdを設定し、対象クライアント以外へのネットワーク可視性を遮断します。
	/// Spawn前・Spawn後のどちらでも呼び出せます。
	/// </summary>
	public void ConfigureScope(ulong assignedClientId)
	{
		m_PendingAssignedClientId = assignedClientId;
		m_HasPendingScope = true;

		if (!IsSpawned || !IsServer)
		{
			return;
		}

		m_AssignedClientId.Value = assignedClientId;
		m_IsScoped.Value = true;
		if (m_CachedBall != null)
		{
			m_CachedBall.SetMatchPaused(false);
		}
		RefreshVisibility();
	}

	/// <summary>
	/// サーバー側で現在の接続クライアントに対してネットワーク可視性を再評価します。
	/// </summary>
	public void RefreshVisibility()
	{
		if (!IsSpawned || !IsServer || NetworkManager == null || NetworkObject == null)
		{
			return;
		}

		IReadOnlyList<ulong> clientIds = NetworkManager.ConnectedClientsIds;
		for (int i = 0; i < clientIds.Count; i++)
		{
			ulong clientId = clientIds[i];
			// NGO仕様上、サーバー(Host)自身からは常に可視を維持し、Host端末上での隔離は各判定ヘルパーで行います。
			if (clientId == NetworkManager.ServerClientId)
			{
				continue;
			}

			bool shouldShow = IsClientVisible(clientId);
			bool currentlyShown = NetworkObject.IsNetworkVisibleTo(clientId);

			if (shouldShow && !currentlyShown)
			{
				NetworkObject.NetworkShow(clientId);
			}
			else if (!shouldShow && currentlyShown)
			{
				NetworkObject.NetworkHide(clientId);
			}
		}
	}

	private bool IsClientVisible(ulong clientId)
	{
		if (NetworkManager != null && clientId == NetworkManager.ServerClientId)
		{
			return true;
		}

		if (!IsScoped)
		{
			return true;
		}

		return clientId == AssignedClientId;
	}

	/// <summary>
	/// 指定GameObjectがアクティブなTutorialScopeを持っているか確認します。
	/// </summary>
	public static bool TryGetActiveScope(GameObject target, out TutorialScope scope)
	{
		scope = null;
		if (target == null)
		{
			return false;
		}

		if (target.TryGetComponent(out TutorialScope found) && found.IsScoped)
		{
			scope = found;
			return true;
		}

		return false;
	}

	/// <summary>
	/// 指定GameObjectがローカルプレイヤーから参照・表示可能か判定します。
	/// Host端末上で他プレイヤー担当のチュートリアルNPC/ボールを除外する用途にも使用します。
	/// </summary>
	public static bool IsVisibleToLocalPlayer(GameObject target)
	{
		if (!TryGetActiveScope(target, out TutorialScope scope))
		{
			return true;
		}

		if (SpectatorDisplayManager.IsLocalSpectator)
		{
			return false;
		}

		NetworkManager networkManager = NetworkManager.Singleton;
		if (networkManager == null || !networkManager.IsListening)
		{
			return true;
		}

		return scope.AssignedClientId == networkManager.LocalClientId;
	}

	/// <summary>
	/// 2つのGameObjectが同一スコープで相互に操作・衝突・ロックオン可能か判定します。
	/// 通常オブジェクト同士はtrue、スコープ付きと通常本戦ボール等の混在はfalseを返します。
	/// </summary>
	public static bool CanInteract(GameObject first, GameObject second)
	{
		if (first == null || second == null)
		{
			return false;
		}

		bool firstScoped = TryGetActiveScope(first, out TutorialScope firstScope);
		bool secondScoped = TryGetActiveScope(second, out TutorialScope secondScope);

		if (!firstScoped && !secondScoped)
		{
			return true;
		}

		if (firstScoped && secondScoped)
		{
			return firstScope.AssignedClientId == secondScope.AssignedClientId;
		}

		// 片方のみスコープ付きの場合、もう片方が担当プレイヤーのPlayerObjectであれば許可します。
		TutorialScope activeScope = firstScoped ? firstScope : secondScope;
		GameObject unscopedObject = firstScoped ? second : first;
		if (unscopedObject.TryGetComponent(out NetworkObject unscopedNetObj) && unscopedNetObj.IsSpawned)
		{
			return unscopedNetObj.IsPlayerObject && unscopedNetObj.OwnerClientId == activeScope.AssignedClientId;
		}

		return false;
	}

	/// <summary>
	/// 指定プレイヤー(ClientId)に割り当てられた有効なチュートリアル用ボールを取得します。
	/// </summary>
	public static bool TryGetScopedBall(ulong clientId, out BallController ball)
	{
		for (int i = 0; i < m_ActiveScopes.Count; i++)
		{
			TutorialScope scope = m_ActiveScopes[i];
			if (scope == null || !scope.IsScoped || scope.AssignedClientId != clientId)
			{
				continue;
			}

			if (scope.m_CachedBall != null && scope.m_CachedBall.IsSpawned)
			{
				ball = scope.m_CachedBall;
				return true;
			}
		}

		ball = null;
		return false;
	}
}
