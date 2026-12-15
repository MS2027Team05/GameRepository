/// <summary>
/// 特殊移動のゲーム側通知を共通チャンネルへ渡します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	public bool IsSpecialMoveAiming => Current(EPlayerAnimationChannel.SpecialMove) == EPlayerAnimation.SpecialMoveAim ||
		Current(EPlayerAnimationChannel.SpecialMove) == EPlayerAnimation.SpecialMoveStandby ||
		Current(EPlayerAnimationChannel.SpecialMove) == EPlayerAnimation.SpecialMoveAirAim ||
		Current(EPlayerAnimationChannel.SpecialMove) == EPlayerAnimation.SpecialMoveAirStandby;
	public bool IsSpecialMoveAimComplete => IsSpecialMoveAiming &&
		(Current(EPlayerAnimationChannel.SpecialMove) == EPlayerAnimation.SpecialMoveStandby ||
			Current(EPlayerAnimationChannel.SpecialMove) == EPlayerAnimation.SpecialMoveAirStandby ||
			State(EPlayerAnimationChannel.SpecialMove).IsComplete(Definition(Current(EPlayerAnimationChannel.SpecialMove)), AnimationTime, HasAnimationBall));
	public bool BeginSpecialMoveAim(bool airborne = false)
	{
		if (IsRespawning || IsAcquisitionBusy || IsStunPlaying) return false;
		return Request(EPlayerAnimationChannel.SpecialMove,
			airborne ? EPlayerAnimation.SpecialMoveAirAim : EPlayerAnimation.SpecialMoveAim);
	}
	public void PlaySpecialMoveJump() => Request(EPlayerAnimationChannel.SpecialMove, EPlayerAnimation.SpecialMoveJump);
	public void PlaySpecialMoveAirJump() => Request(EPlayerAnimationChannel.SpecialMove, EPlayerAnimation.SpecialMoveAirJump);
	public void PlaySpecialMoveFall() => Request(EPlayerAnimationChannel.SpecialMove, EPlayerAnimation.SpecialMoveFall);
	public void PlaySpecialMoveLanding()
	{
		if (Current(EPlayerAnimationChannel.SpecialMove) != EPlayerAnimation.None && !IsRespawning)
			Request(EPlayerAnimationChannel.SpecialMove, EPlayerAnimation.SpecialMovePassive);
	}
	public void CancelSpecialMoveAnimation() => Request(EPlayerAnimationChannel.SpecialMove, EPlayerAnimation.None);
}
