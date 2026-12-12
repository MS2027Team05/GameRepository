/// <summary>
/// 特殊移動のゲーム側通知を共通チャンネルへ渡します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	public bool IsSpecialMoveJumping => State(EPlayerAnimationChannel.SpecialMove)
		.Resolve(m_AnimationCatalog, AnimationTime).m_Animation == EPlayerAnimation.SpecialMoveJump;

	public bool IsSpecialMoveAiming => Current(EPlayerAnimationChannel.SpecialMove) == EPlayerAnimation.SpecialMoveAim ||
		Current(EPlayerAnimationChannel.SpecialMove) == EPlayerAnimation.SpecialMoveStandby;
	public bool IsSpecialMoveAimComplete => IsSpecialMoveAiming &&
		(Current(EPlayerAnimationChannel.SpecialMove) == EPlayerAnimation.SpecialMoveStandby ||
			State(EPlayerAnimationChannel.SpecialMove).Elapsed(AnimationTime) >= Duration(EPlayerAnimation.SpecialMoveAim));
	public bool BeginSpecialMoveAim()
	{
		if (IsRespawning || IsAcquisitionBusy || IsStunPlaying) return false;
		return Request(EPlayerAnimationChannel.SpecialMove, EPlayerAnimation.SpecialMoveAim);
	}
	public void PlaySpecialMoveJump() => Request(EPlayerAnimationChannel.SpecialMove, EPlayerAnimation.SpecialMoveJump);
	public void PlaySpecialMoveFall() => Request(EPlayerAnimationChannel.SpecialMove, EPlayerAnimation.SpecialMoveFall);
	public void PlaySpecialMoveLanding()
	{
		if (Current(EPlayerAnimationChannel.SpecialMove) != EPlayerAnimation.None && !IsRespawning)
			Request(EPlayerAnimationChannel.SpecialMove, EPlayerAnimation.SpecialMovePassive);
	}
	public void CancelSpecialMoveAnimation() => Request(EPlayerAnimationChannel.SpecialMove, EPlayerAnimation.None);
}
