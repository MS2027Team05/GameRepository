/// <summary>
/// 投球の開始要求と共通定義の通知位置を、ゲーム側の発射処理へ接続します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	public bool IsThrowAiming => Current(EPlayerAnimationChannel.Throw) == EPlayerAnimation.ThrowSet;
	public bool IsThrowPlaying => Current(EPlayerAnimationChannel.Throw) == EPlayerAnimation.ThrowPlay &&
		!State(EPlayerAnimationChannel.Throw).IsComplete(Definition(EPlayerAnimation.ThrowPlay), AnimationTime);
	private bool CanStartThrow() => !IsRespawning && !IsStunPlaying && !IsAcquisitionActive &&
		Definition(EPlayerAnimation.ThrowSet) != null && Definition(EPlayerAnimation.ThrowPlay) != null;
	public bool BeginThrowSet() => CanStartThrow() && !IsThrowPlaying && Request(EPlayerAnimationChannel.Throw, EPlayerAnimation.ThrowSet);
	public bool BeginThrowPlay() => CanStartThrow() && !IsThrowPlaying && Request(EPlayerAnimationChannel.Throw, EPlayerAnimation.ThrowPlay);
	public void CancelThrowAnimation() => Request(EPlayerAnimationChannel.Throw, EPlayerAnimation.None);
	private void UpdateThrowRequirements()
	{
		if (IsThrowAiming && (m_BallCarrier == null || !m_BallCarrier.HasBall)) CancelThrowAnimation();
	}
}
