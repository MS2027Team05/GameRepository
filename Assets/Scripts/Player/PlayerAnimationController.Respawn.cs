/// <summary>
/// リスポーン時の割り込みを共通状態へ反映します。終了判定は共通の遷移処理で行います。
/// </summary>
public sealed partial class PlayerAnimationController
{
	public bool IsRespawning => Current(EPlayerAnimationChannel.Respawn) == EPlayerAnimation.Respawn &&
		!State(EPlayerAnimationChannel.Respawn).IsComplete(Definition(EPlayerAnimation.Respawn), AnimationTime);
	public void ResetForRespawn()
	{
		if (!CanControlAnimation) return;
		CancelThrowAnimation(); CancelSpecialMoveAnimation(); CancelAcquisitionAnimation();
		Request(EPlayerAnimationChannel.Stun, EPlayerAnimation.None);
		Request(EPlayerAnimationChannel.Locomotion, EPlayerAnimation.Idle);
		Request(EPlayerAnimationChannel.Respawn, EPlayerAnimation.Respawn, AnimationTime);
	}
}
