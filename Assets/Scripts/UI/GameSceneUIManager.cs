
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// GameScene側のCanvasに配置されたUIを、ローカルPlayerへ接続する管理クラス。
/// </summary>
public class GameSceneUIManager : MonoBehaviour
{
	[Header("Canvas UI")]
	[SerializeField] private GameObject m_AimReticle;
	[SerializeField] private PlayerResourceGaugeUI m_ResourceGaugeUI;
	[SerializeField] private PlayerChargeProgress m_ChargeProgressUI;
	[SerializeField] private RectTransform m_LockOnTargetMarker;
	[SerializeField] private PlayerWorldTargetUI m_WorldTargetUI;
	[SerializeField] private PlayerActionHelpUI m_ActionHelpUI;

	// 接続済みのローカルPlayer
	private NetworkObject m_AttachedPlayerObject;

	private void Update()
	{
		// すでに接続したPlayerが存在する場合は何もしない
		if (m_AttachedPlayerObject != null)
		{
			// PlayerがSpawn中なら接続済み
			if (m_AttachedPlayerObject.IsSpawned)
			{
				return;
			}

			// Despawnされた場合は再接続できるようにする
			m_AttachedPlayerObject = null;
		}

		TryConnectLocalPlayer();
	}

	/// <summary>
	/// ローカルPlayerを取得してUIを接続する。
	/// </summary>
	private void TryConnectLocalPlayer()
	{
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

		// エネルギーゲージ全体のRectTransformを取得
		RectTransform resourceGaugeRect = null;

		if (m_ResourceGaugeUI != null)
		{
			resourceGaugeRect =
				m_ResourceGaugeUI.GetComponent<RectTransform>();
		}

		// ロックオンUI
		if (lockOnManager != null)
		{
			lockOnManager.SetUIReferences(
				resourceGaugeRect,
				m_LockOnTargetMarker,
				m_AimReticle,
				null,
				playerCamera
			);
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

		Debug.Log("[GameSceneUIManager] ローカルPlayerとUIを接続しました。");
	}
}
