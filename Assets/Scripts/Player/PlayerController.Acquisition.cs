/// <summary>
/// 取得表示と他の行動の競合を解消し、取得中断をボール側へ通知します。
/// </summary>
public partial class PlayerController
{
	public void PrepareForBallAcquisition()
	{
		if (IsSpawned && !IsOwner) return;
		CancelActiveSubAction();
		CancelPendingBallThrow();
		if (m_IsMoveActionHeld || m_IsMoveActionPending || m_HasPendingAirMove) CancelPendingMoveAction();
	}

	private void CancelBallAcquisition()
	{
		(m_BallCarrier as PlayerBallCarrier)?.CancelAcquisition();
		(m_ElectricAction as ElectricAction)?.CancelPendingElectricAction();
		m_AnimationController?.CancelAcquisitionAnimation();
	}
}
