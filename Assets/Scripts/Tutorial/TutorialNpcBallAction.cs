using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// チュートリアルNPCのボール奪取(電撃チャージ・発射・引き寄せ・スタン)および
/// 追尾パス返球(投球モーション・手離れ射出)の実処理を担当するコンポーネント。
/// インゲームのPlayer / ElectricAction / PlayerBallCarrierと同一の実行経路を使用します。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(PlayerBallCarrier))]
[RequireComponent(typeof(PlayerAnimationController))]
public sealed class TutorialNpcBallAction : MonoBehaviour
{
	[Header("電撃奪取設定(Player.prefabのElectricActionと同値を設定)")]
	[SerializeField] private float m_ElectricChargeDuration;
	[SerializeField] private float m_StunDuration;

	private NetworkObject m_NetworkObject;
	private PlayerBallCarrier m_BallCarrier;
	private PlayerAnimationController m_AnimationController;
	private PlayerNetworkProfile m_Profile;
	private IStunnable m_Stunnable;

	private BallController m_PendingStealBall;
	private NetworkObject m_PendingPassTarget;
	private uint m_ElectricRequestVersion;
	private bool m_IsChargingSteal;
	private bool m_WaitingStealShot;
	private bool m_WaitingThrowRelease;
	private float m_StealChargeTimer;

	/// <summary>
	/// 味方NPCが追尾パスを射出した際に通知します(送信先プレイヤーのNetworkObject)。
	/// </summary>
	public event Action<NetworkObject> PassDispatched;

	/// <summary>
	/// 奪取または返球のアクションシーケンスが進行中か取得します。
	/// </summary>
	public bool IsActionInProgress => m_IsChargingSteal || m_WaitingStealShot || m_WaitingThrowRelease;

	private bool IsSpawnedServer => m_NetworkObject != null &&
		m_NetworkObject.IsSpawned &&
		m_NetworkObject.NetworkManager != null &&
		m_NetworkObject.NetworkManager.IsServer;

	private void Awake()
	{
		m_NetworkObject = GetComponent<NetworkObject>();
		m_BallCarrier = GetComponent<PlayerBallCarrier>();
		m_AnimationController = GetComponent<PlayerAnimationController>();
		m_Profile = GetComponent<PlayerNetworkProfile>();
		m_Stunnable = GetComponent<IStunnable>();
	}

	private void OnEnable()
	{
		if (m_AnimationController != null)
		{
			m_AnimationController.UltraShotCompleted += HandleUltraShotCompleted;
			m_AnimationController.ThrowReleaseReached += HandleThrowReleaseReached;
		}
	}

	private void OnDisable()
	{
		if (m_AnimationController != null)
		{
			m_AnimationController.UltraShotCompleted -= HandleUltraShotCompleted;
			m_AnimationController.ThrowReleaseReached -= HandleThrowReleaseReached;
		}

		CancelPendingActions();
	}

	private void Update()
	{
		if (!m_IsChargingSteal)
		{
			return;
		}

		if (!IsSpawnedServer)
		{
			CancelPendingActions();
			return;
		}

		if (m_Stunnable != null && m_Stunnable.IsStunned)
		{
			CancelPendingActions();
			return;
		}

		if (m_PendingStealBall == null ||
			!m_PendingStealBall.IsSpawned ||
			m_PendingStealBall.IsStealing ||
			m_BallCarrier.HasBall)
		{
			CancelPendingActions();
			return;
		}

		m_StealChargeTimer += Time.deltaTime;
		if (m_StealChargeTimer < Mathf.Max(0f, m_ElectricChargeDuration))
		{
			return;
		}

		m_IsChargingSteal = false;
		m_AnimationController.SetUltraChargeFull(true);

		if (!m_AnimationController.BeginUltraShot())
		{
			Debug.LogWarning("[TutorialNpcBallAction] 電撃発射アニメーションの開始に失敗しました。", this);
			CancelPendingActions();
			return;
		}

		m_WaitingStealShot = true;
	}

	/// <summary>
	/// サーバー側で敵NPCによるボール奪取シーケンスを開始します。
	/// インゲームと同様に電撃チャージ・発射・引き寄せ・元保持者へのスタンを順番に実行します。
	/// </summary>
	public bool BeginSteal(BallController ball)
	{
		if (!IsSpawnedServer)
		{
			return false;
		}

		if (ball == null || !ball.IsSpawned || ball.IsStealing)
		{
			return false;
		}

		if (m_BallCarrier.HasBall || IsActionInProgress)
		{
			return false;
		}

		if (m_Stunnable != null && m_Stunnable.IsStunned)
		{
			return false;
		}

		if (!TutorialScope.CanInteract(gameObject, ball.gameObject))
		{
			return false;
		}

		if (ball.HasHolder && !IsEnemyHolder(ball.CurrentHolderNetworkObjectId))
		{
			return false;
		}

		m_ElectricRequestVersion++;
		m_PendingStealBall = ball;
		m_StealChargeTimer = 0f;

		if (!m_AnimationController.BeginUltraSet())
		{
			m_PendingStealBall = null;
			Debug.LogWarning("[TutorialNpcBallAction] 電撃構えアニメーションの開始に失敗しました。AnimationCatalogとAcquisitionSettingsの設定を確認してください。", this);
			return false;
		}

		m_IsChargingSteal = true;
		return true;
	}

	/// <summary>
	/// サーバー側で味方NPCによる対象プレイヤーへの追尾パス返球シーケンスを開始します。
	/// インゲームと同様に投球モーションを再生し、手離れ通知で追尾パスを射出します。
	/// </summary>
	public bool BeginPassToPlayer(NetworkObject targetPlayer)
	{
		if (!IsSpawnedServer)
		{
			return false;
		}

		if (targetPlayer == null || !targetPlayer.IsSpawned)
		{
			return false;
		}

		if (!m_BallCarrier.HasBall || IsActionInProgress)
		{
			return false;
		}

		if (m_Stunnable != null && m_Stunnable.IsStunned)
		{
			return false;
		}

		if (!TutorialScope.CanInteract(gameObject, targetPlayer.gameObject))
		{
			return false;
		}

		m_PendingPassTarget = targetPlayer;
		if (!m_AnimationController.BeginThrowPlay())
		{
			m_PendingPassTarget = null;
			Debug.LogWarning("[TutorialNpcBallAction] 投球アニメーションの開始に失敗しました。AnimationCatalogの設定を確認してください。", this);
			return false;
		}

		m_WaitingThrowRelease = true;
		return true;
	}

	/// <summary>
	/// 進行中の奪取・返球シーケンスおよび引き寄せ予約をキャンセルします。
	/// </summary>
	public void CancelPendingActions()
	{
		bool wasWaitingPull = m_WaitingStealShot || m_BallCarrier != null && m_BallCarrier.HasPullReservation;

		m_IsChargingSteal = false;
		m_WaitingStealShot = false;
		m_WaitingThrowRelease = false;
		m_StealChargeTimer = 0f;
		m_PendingStealBall = null;
		m_PendingPassTarget = null;

		if (wasWaitingPull)
		{
			m_ElectricRequestVersion++;
			if (m_BallCarrier != null && IsSpawnedServer)
			{
				m_BallCarrier.CancelPullByServer(m_ElectricRequestVersion);
			}
		}

		if (m_AnimationController != null)
		{
			m_AnimationController.CancelAcquisitionAnimation();
			m_AnimationController.CancelThrowAnimation();
		}
	}

	private void HandleUltraShotCompleted()
	{
		if (!m_WaitingStealShot)
		{
			return;
		}

		m_WaitingStealShot = false;
		BallController targetBall = m_PendingStealBall;
		m_PendingStealBall = null;

		if (targetBall == null ||
			!targetBall.IsSpawned ||
			targetBall.IsStealing ||
			!IsSpawnedServer ||
			m_BallCarrier.HasBall ||
			(m_Stunnable != null && m_Stunnable.IsStunned) ||
			!TutorialScope.CanInteract(gameObject, targetBall.gameObject))
		{
			m_AnimationController.EndUltraShotWithoutPull();
			return;
		}

		if (!m_BallCarrier.PrepareElectricRequestServer(m_ElectricRequestVersion, false))
		{
			m_AnimationController.EndUltraShotWithoutPull();
			return;
		}

		if (targetBall.HasHolder)
		{
			ulong previousHolderObjectId = targetBall.CurrentHolderNetworkObjectId;
			if (!TryGetSpawnedObject(previousHolderObjectId, out NetworkObject previousHolder) ||
				!IsEnemyHolder(previousHolderObjectId))
			{
				m_AnimationController.EndUltraShotWithoutPull();
				return;
			}

			bool stealStarted = targetBall.TryStealHolder(
				m_NetworkObject.OwnerClientId,
				m_NetworkObject.NetworkObjectId);

			if (!stealStarted)
			{
				m_AnimationController.EndUltraShotWithoutPull();
				return;
			}

			IStunnable previousStunnable = previousHolder.GetComponent<IStunnable>();
			previousStunnable?.ApplyTimedStunServer(m_StunDuration, NetworkManager.Singleton.ServerTime.Time);
			return;
		}

		bool pullStarted = targetBall.TryStealHolder(
			m_NetworkObject.OwnerClientId,
			m_NetworkObject.NetworkObjectId);

		if (!pullStarted)
		{
			m_AnimationController.EndUltraShotWithoutPull();
		}
	}

	private void HandleThrowReleaseReached()
	{
		if (!m_WaitingThrowRelease)
		{
			return;
		}

		m_WaitingThrowRelease = false;
		NetworkObject targetPlayer = m_PendingPassTarget;
		m_PendingPassTarget = null;

		if (targetPlayer == null ||
			!targetPlayer.IsSpawned ||
			!IsSpawnedServer ||
			!m_BallCarrier.HasBall ||
			(m_Stunnable != null && m_Stunnable.IsStunned) ||
			!TutorialScope.CanInteract(gameObject, targetPlayer.gameObject))
		{
			return;
		}

		BallController heldBall = m_BallCarrier.HeldBall;
		if (heldBall == null ||
			!heldBall.IsSpawned ||
			heldBall.CurrentHolderNetworkObjectId != m_NetworkObject.NetworkObjectId)
		{
			return;
		}

		if (heldBall.TryStartHomingPass(targetPlayer.transform))
		{
			PassDispatched?.Invoke(targetPlayer);
		}
	}

	private bool IsEnemyHolder(ulong holderNetworkObjectId)
	{
		if (m_Profile == null || m_Profile.Team == ETeamType.None)
		{
			return false;
		}

		if (!TryGetSpawnedObject(holderNetworkObjectId, out NetworkObject holderObject))
		{
			return false;
		}

		PlayerNetworkProfile holderProfile = holderObject.GetComponent<PlayerNetworkProfile>();
		return holderProfile != null &&
			holderProfile.Team != ETeamType.None &&
			holderProfile.Team != m_Profile.Team;
	}

	private static bool TryGetSpawnedObject(ulong networkObjectId, out NetworkObject networkObject)
	{
		networkObject = null;
		if (NetworkManager.Singleton == null || NetworkManager.Singleton.SpawnManager == null)
		{
			return false;
		}

		return NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(
			networkObjectId,
			out networkObject);
	}
}
