using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// GameScene側のCanvasに配置されたUIを、ローカルPlayerへ接続および表示制御する管理クラス。
/// </summary>
public class GameSceneUIManager : MonoBehaviour
{
	[Flags]
	public enum EPlayerHudHideReason
	{
		None = 0,
		Spectator = 1 << 0,
		Replay = 1 << 1,
		OpeningCutscene = 1 << 2
	}

	[Header("Canvas UI")]
	[SerializeField] private GameObject m_AimReticle;
	[SerializeField] private PlayerResourceGaugeUI m_ResourceGaugeUI;
	[SerializeField] private PlayerChargeProgress m_ChargeProgressUI;
	[SerializeField] private RectTransform m_LockOnTargetMarker;
	[SerializeField] private PlayerWorldTargetUI m_WorldTargetUI;
	[SerializeField] private PlayerActionHelpUI m_ActionHelpUI;

	[Header("表示・非表示制御対象Canvas")]
	[Tooltip("リプレイ・観戦・カットシーン中に非表示へ切り替えるプレイヤーUI用Canvasを指定します。未指定時は自身および子階層のCanvasを対象にします。")]
	[SerializeField] private Canvas[] m_PlayerHudCanvases;

	private static GameSceneUIManager m_Instance;
	private static EPlayerHudHideReason m_HideReasons;

	private readonly List<Canvas> m_ResolvedHudCanvases = new List<Canvas>(8);

	// 接続済みのローカルPlayer
	private NetworkObject m_AttachedPlayerObject;

	/// <summary>
	/// プレイヤーHUDの非表示理由を設定・解除し、表示状態を更新します。
	/// </summary>
	public static void SetHudHidden(EPlayerHudHideReason reason, bool isHidden)
	{
		if (isHidden)
		{
			m_HideReasons |= reason;
		}
		else
		{
			m_HideReasons &= ~reason;
		}

		if (m_Instance != null)
		{
			m_Instance.RefreshHudVisibility();
		}
	}

	/// <summary>
	/// 現在の接続状態・非表示理由に合わせてプレイヤーHUDのCanvas表示を再同期します。
	/// </summary>
	public static void RefreshVisibility()
	{
		if (m_Instance != null)
		{
			m_Instance.RefreshHudVisibility();
		}
	}

	private void Awake()
	{
		m_Instance = this;
		ResolveHudCanvases();
		RefreshHudVisibility();
	}

	private void OnDestroy()
	{
		if (m_Instance == this)
		{
			m_Instance = null;
			m_HideReasons = EPlayerHudHideReason.None;
		}
	}

	private void Update()
	{
		// すでに接続したPlayerが存在する場合は接続維持を確認
		if (m_AttachedPlayerObject != null)
		{
			if (m_AttachedPlayerObject.IsSpawned)
			{
				return;
			}

			// Despawnされた場合は非表示にして再接続待機へ戻す
			m_AttachedPlayerObject = null;
			RefreshHudVisibility();
		}

		TryConnectLocalPlayer();
	}

	private void ResolveHudCanvases()
	{
		m_ResolvedHudCanvases.Clear();

		if (m_PlayerHudCanvases != null && m_PlayerHudCanvases.Length > 0)
		{
			for (int i = 0; i < m_PlayerHudCanvases.Length; i++)
			{
				AddCanvasTree(m_PlayerHudCanvases[i]);
			}
		}

		if (m_ResolvedHudCanvases.Count == 0)
		{
			Canvas[] localCanvases = GetComponentsInChildren<Canvas>(true);
			for (int i = 0; i < localCanvases.Length; i++)
			{
				AddUniqueCanvas(localCanvases[i]);
			}
		}
	}

	private void AddCanvasTree(Canvas rootCanvas)
	{
		if (rootCanvas == null)
		{
			return;
		}

		Canvas[] childCanvases = rootCanvas.GetComponentsInChildren<Canvas>(true);
		for (int i = 0; i < childCanvases.Length; i++)
		{
			AddUniqueCanvas(childCanvases[i]);
		}
	}

	private void AddUniqueCanvas(Canvas canvas)
	{
		if (canvas != null && !m_ResolvedHudCanvases.Contains(canvas))
		{
			m_ResolvedHudCanvases.Add(canvas);
		}
	}

	private void RefreshHudVisibility()
	{
		bool hasConnectedPlayer = m_AttachedPlayerObject != null && m_AttachedPlayerObject.IsSpawned;
		bool isSpectator = SpectatorDisplayManager.IsDisplay1Spectator;
		bool shouldShow = hasConnectedPlayer && !isSpectator && m_HideReasons == EPlayerHudHideReason.None;

		for (int i = 0; i < m_ResolvedHudCanvases.Count; i++)
		{
			Canvas canvas = m_ResolvedHudCanvases[i];
			if (canvas != null && canvas.enabled != shouldShow)
			{
				canvas.enabled = shouldShow;
			}
		}
	}

	/// <summary>
	/// ローカルPlayerを取得してUIを接続する。
	/// </summary>
	private void TryConnectLocalPlayer()
	{
		if (SpectatorDisplayManager.IsDisplay1Spectator)
		{
			return;
		}

		NetworkManager networkManager = NetworkManager.Singleton;

		if (networkManager == null || !networkManager.IsListening)
		{
			return;
		}

		if (networkManager.LocalClient == null)
		{
			return;
		}

		NetworkObject playerObject = networkManager.LocalClient.PlayerObject;

		if (playerObject == null || !playerObject.IsSpawned)
		{
			return;
		}

		// ローカルPlayer以外には接続しない
		if (!playerObject.IsOwner)
		{
			return;
		}

		ConnectUI(playerObject);
	}

	/// <summary>
	/// Playerの各コンポーネントへUIを受け渡す。
	/// </summary>
	private void ConnectUI(NetworkObject playerObject)
	{
		PlayerController playerController =
			playerObject.GetComponentInChildren<PlayerController>(true);

		PlayerAimGuide aimGuide =
			playerObject.GetComponentInChildren<PlayerAimGuide>(true);

		LockOnManager lockOnManager =
			playerObject.GetComponentInChildren<LockOnManager>(true);

		PlayerResourceController resourceController =
			playerObject.GetComponentInChildren<PlayerResourceController>(true);

		PlayerNetworkProfile networkProfile =
			playerObject.GetComponentInChildren<PlayerNetworkProfile>(true);

		ElectricAction electricAction =
			playerObject.GetComponentInChildren<ElectricAction>(true);

		// GameSceneに配置されているMain Cameraを取得
		Camera playerCamera = Camera.main;

		// 操作補助UI・チャージUI
		if (playerController != null)
		{
			playerController.SetActionHelpUI(m_ActionHelpUI);
			playerController.SetChargeProgressUI(m_ChargeProgressUI);
		}

		// エイムUI
		if (aimGuide != null)
		{
			aimGuide.SetAimReticle(m_AimReticle);
		}

		// ロックオンUI
		if (lockOnManager != null)
		{
			RectTransform resourceGaugeRect =
				m_ResourceGaugeUI.GetComponent<RectTransform>();

			lockOnManager.SetUIReferences(
				resourceGaugeRect,
				m_LockOnTargetMarker,
				m_AimReticle,
				null,
				playerCamera);
		}

		// Canvas上のチャージUIを初期化
		if (m_ChargeProgressUI != null)
		{
			m_ChargeProgressUI.Initialize(
				electricAction,
				playerObject
			);
		}

		// リソースゲージUI
		if (resourceController != null)
		{
			resourceController.SetResourceGaugeUI(m_ResourceGaugeUI);
		}

		// ワールドターゲットUI
		if (m_WorldTargetUI != null)
		{
			m_WorldTargetUI.Initialize(
				m_WorldTargetUI.GetComponent<RectTransform>(),
				playerObject,
				networkProfile,
				playerCamera
			);
		}

		// 接続完了
		m_AttachedPlayerObject = playerObject;
		RefreshHudVisibility();

		Debug.Log("[GameSceneUIManager] ローカルPlayerとUIを接続しました。");
	}
}
