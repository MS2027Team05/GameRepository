using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 解放時の対象を保持し、Shot完了後に一度だけサーバーへ電撃を要求します。
/// </summary>
public partial class ElectricAction
{
	private PlayerAnimationController m_AcquisitionAnimation;
	private PlayerBallCarrier m_AcquisitionCarrier;
	private bool m_HasPendingElectricShot;
	private bool m_WaitingElectricResponse;
	private ulong m_PendingElectricTarget;
	private ELockOnTargetType m_PendingElectricTargetType;
	private bool m_PendingElectricAirborne;
	private uint m_ElectricRequestVersion;
	public uint ElectricRequestVersion => m_ElectricRequestVersion;

	private void InitializeAcquisitionAction()
	{
		m_AcquisitionAnimation = GetComponent<PlayerAnimationController>();
		m_AcquisitionCarrier = GetComponent<PlayerBallCarrier>();
		if (m_AcquisitionAnimation != null) m_AcquisitionAnimation.UltraShotCompleted += HandleUltraShotCompleted;
	}

	private bool QueueElectricAfterShot(ulong target, ELockOnTargetType type)
	{
		if (m_AcquisitionAnimation == null || !m_AcquisitionAnimation.BeginUltraShot()) return false;
		m_PendingElectricTarget = target;
		m_PendingElectricTargetType = type;
		m_PendingElectricAirborne = m_AcquisitionAnimation.IsAirAcquisition;
		m_HasPendingElectricShot = true;
		return true;
	}

	private void HandleUltraShotCompleted()
	{
		if (!m_HasPendingElectricShot)
		{
			if (!m_WaitingElectricResponse) m_AcquisitionAnimation.EndUltraShotWithoutPull();
			return;
		}
		m_HasPendingElectricShot = false;
		if (!IsOwner || m_AcquisitionCarrier == null || m_AcquisitionCarrier.HasBall)
		{
			m_AcquisitionAnimation.EndUltraShotWithoutPull();
			return;
		}
		m_WaitingElectricResponse = true;
		RequestElectricHitServerRpc(m_PendingElectricTarget, m_PendingElectricTargetType, m_ElectricRequestVersion, m_PendingElectricAirborne);
	}

	public void CancelPendingElectricAction()
	{
		m_HasPendingElectricShot = false;
		m_WaitingElectricResponse = false;
		m_ElectricRequestVersion++;
		m_AcquisitionAnimation?.CancelAcquisitionAnimation();
	}

	[Rpc(SendTo.Server)]
	private void RequestElectricHitServerRpc(ulong target, ELockOnTargetType type, uint version, bool airborne, RpcParams rpcParams = default)
	{
		if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
		bool accepted = m_AcquisitionCarrier != null && m_AcquisitionCarrier.PrepareElectricRequestServer(version, airborne);
		if (accepted) ApplyElectricHitServer(target, type);
		ReceiveElectricResultOwnerRpc(version, accepted && m_AcquisitionCarrier.HasPullReservation);
	}

	[Rpc(SendTo.Owner)]
	private void ReceiveElectricResultOwnerRpc(uint version, bool pulling)
	{
		if (version != m_ElectricRequestVersion || !m_WaitingElectricResponse) return;
		m_WaitingElectricResponse = false;
		if (!pulling) m_AcquisitionAnimation.EndUltraShotWithoutPull();
	}

	public override void OnNetworkDespawn()
	{
		m_HasPendingElectricShot = false;
		m_WaitingElectricResponse = false;
		m_ElectricRequestVersion++;
		base.OnNetworkDespawn();
	}

	public override void OnDestroy()
	{
		if (m_AcquisitionAnimation != null) m_AcquisitionAnimation.UltraShotCompleted -= HandleUltraShotCompleted;
		base.OnDestroy();
	}
}
