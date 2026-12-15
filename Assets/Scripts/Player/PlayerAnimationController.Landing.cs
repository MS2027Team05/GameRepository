/// <summary>
/// 接地検出の結果を受け取り、共通の状態遷移へ通知します。
/// 再生終了によるPassiveからLandingへの移行は共通定義で管理します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	public bool IsLandingRecovery => !IsRespawning &&
		(Current(EPlayerAnimationChannel.SpecialMove) == EPlayerAnimation.SpecialMovePassive ||
			Current(EPlayerAnimationChannel.SpecialMove) == EPlayerAnimation.SpecialMoveLanding);
	private void UpdateLandingRecovery()
	{
		if (!CanControlAnimation || IsRespawning || IsStunPlaying ||
			Current(EPlayerAnimationChannel.SpecialMove) != EPlayerAnimation.SpecialMovePassive) return;
		if (m_LandingContact != null && m_LandingContact.HasLandingContact(m_BallCarrier != null && m_BallCarrier.HasBall))
			Request(EPlayerAnimationChannel.SpecialMove, EPlayerAnimation.SpecialMoveLanding);
	}
}
