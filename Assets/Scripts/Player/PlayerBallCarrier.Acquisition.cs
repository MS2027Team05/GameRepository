using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 取得経路と引き寄せ予約をサーバーで管理し、Ownerへ再生段階を通知します。
/// </summary>
public partial class PlayerBallCarrier
{
	private PlayerAnimationController m_AcquisitionAnimation;
	private ElectricAction m_AcquisitionElectric;
	private IStunnable m_AcquisitionStunnable;
	private BallController m_ServerPullBall;
	private uint m_ServerAcquisitionGeneration;
	private uint m_ClientAcquisitionGeneration;
	private uint m_ServerElectricVersion;
	private uint m_ServerPullElectricVersion;
	private bool m_ServerElectricAirborne;
	private bool m_ServerPullAirborne;
	private uint m_CancelledElectricVersion;
	public bool HasPullReservation => m_ServerPullBall != null;
	public bool IsAirPullServer => m_ServerPullAirborne;
	public BallAcquisitionAnimationSettings AcquisitionSettings => m_AcquisitionAnimation != null ? m_AcquisitionAnimation.AcquisitionSettings : null;

	private void InitializeAcquisitionCarrier()
	{
		m_AcquisitionAnimation = GetComponent<PlayerAnimationController>();
		m_AcquisitionElectric = GetComponent<ElectricAction>();
		m_AcquisitionStunnable = GetComponent<IStunnable>();
	}

	public bool CanPickUpBallServer()
	{
		return !HasBall && !HasPullReservation && m_AcquisitionAnimation != null &&
			!m_AcquisitionAnimation.IsRespawning && !m_AcquisitionAnimation.IsAcquisitionBusy;
	}

	public bool PrepareElectricRequestServer(uint version, bool airborne)
	{
		if (!IsServer || version <= m_CancelledElectricVersion || HasBall || HasPullReservation ||
			m_AcquisitionAnimation == null || m_AcquisitionAnimation.IsRespawning ||
			airborne && (AcquisitionSettings == null || !AcquisitionSettings.SupportsAirUltra)) return false;
		m_ServerElectricVersion = version;
		m_ServerElectricAirborne = airborne;
		return true;
	}

	public bool CanBeginPullServer()
	{
		return !HasBall && !HasPullReservation && AcquisitionSettings != null && AcquisitionSettings.IsConfigured &&
			m_AcquisitionAnimation != null && !m_AcquisitionAnimation.IsRespawning;
	}

	public void NotifyContactAcquiredServer(bool flying)
	{
		if (!IsServer || !IsSpawned) return;
		m_ServerAcquisitionGeneration++;
		ApplyAcquisitionStageOwnerRpc(flying ? EBallAcquisitionPhase.Catch : EBallAcquisitionPhase.LiftUp,
			NetworkManager.ServerTime.Time, m_ServerAcquisitionGeneration, false, 0, false);
	}

	public void BeginPullServer(BallController ball, double startedAt)
	{
		m_ServerPullBall = ball;
		m_ServerPullElectricVersion = m_ServerElectricVersion;
		// チャージ開始時に選んだ版を、引き寄せ完了までサーバーとOwnerで共有します。
		m_ServerPullAirborne = m_ServerElectricAirborne;
		m_ServerAcquisitionGeneration++;
		SendPullStage(EBallAcquisitionPhase.Running, startedAt);
	}

	public bool IsPullReservationValid(BallController ball)
	{
		return m_ServerPullBall == ball && m_AcquisitionAnimation != null && !m_AcquisitionAnimation.IsRespawning &&
			(m_AcquisitionStunnable == null || !m_AcquisitionStunnable.IsStunned);
	}

	public void NotifyPullContainServer(double startedAt) => SendPullStage(EBallAcquisitionPhase.Contain, startedAt);

	public void NotifyPullCatchServer(double startedAt)
	{
		SendPullStage(EBallAcquisitionPhase.Catch, startedAt);
		m_ServerPullBall = null;
	}

	public void NotifyPullCancelledServer(BallController ball)
	{
		if (m_ServerPullBall != ball) return;
		SendPullStage(EBallAcquisitionPhase.None, NetworkManager.ServerTime.Time);
		m_ServerPullBall = null;
	}

	private void SendPullStage(EBallAcquisitionPhase phase, double startedAt)
	{
		if (!IsServer || !IsSpawned) return;
		ApplyAcquisitionStageOwnerRpc(phase, startedAt, m_ServerAcquisitionGeneration, true, m_ServerPullElectricVersion, m_ServerPullAirborne);
	}

	[Rpc(SendTo.Owner)]
	private void ApplyAcquisitionStageOwnerRpc(EBallAcquisitionPhase phase, double startedAt, uint generation, bool pull, uint electricVersion, bool airborne)
	{
		if (generation < m_ClientAcquisitionGeneration || m_AcquisitionAnimation == null) return;
		if (generation != m_ClientAcquisitionGeneration) m_AwaitingThrowResult = false;
		// 電撃操作が切り替わって再生を省く場合も、投球の照合にはHostが発行した最新の番号を使います。
		m_ClientAcquisitionGeneration = generation;
		// ElectricActionを持たないNPCでは、サーバーが発行した取得番号の順序検証のみで引き寄せ段階を反映します。
		if (pull && m_AcquisitionElectric != null && electricVersion != m_AcquisitionElectric.ElectricRequestVersion) return;
		if (!pull && phase != EBallAcquisitionPhase.None)
		{
			airborne = phase == EBallAcquisitionPhase.Catch && m_PlayerController != null && m_PlayerController.IsFalling &&
				AcquisitionSettings != null && AcquisitionSettings.GetDuration(phase, true) > 0f;
			m_PlayerController?.PrepareForBallAcquisition();
		}
		m_AcquisitionAnimation.PlayAcquisitionStage(phase, startedAt, airborne);
	}

	public void SamplePullPose(EBallAcquisitionPhase phase, double startedAt)
	{
		m_AcquisitionAnimation?.SampleServerPullPose(phase, startedAt, m_ServerPullAirborne);
	}

	public void CancelAcquisition()
	{
		if (IsSpawned && IsOwner && m_AcquisitionAnimation != null && m_AcquisitionAnimation.IsAcquisitionActive)
		{
			uint version = m_AcquisitionElectric != null ? m_AcquisitionElectric.ElectricRequestVersion : 0;
			if (IsServer) CancelPullServer(version);
			else CancelPullServerRpc(version);
		}
		m_AcquisitionAnimation?.CancelAcquisitionAnimation();
	}

	[ServerRpc]
	private void CancelPullServerRpc(uint version) => CancelPullServer(version);

	/// <summary>
	/// サーバー側でNPC等の引き寄せキャンセルを直接要求します。
	/// </summary>
	public void CancelPullByServer(uint version)
	{
		if (!IsServer)
		{
			return;
		}

		CancelPullServer(version);
	}

	private void CancelPullServer(uint version)
	{
		m_CancelledElectricVersion = System.Math.Max(m_CancelledElectricVersion, version);
		if (m_ServerPullBall != null && m_ServerPullElectricVersion <= version)
		{
			SendPullStage(EBallAcquisitionPhase.None, NetworkManager.ServerTime.Time);
			m_ServerPullBall = null;
		}
	}
}
