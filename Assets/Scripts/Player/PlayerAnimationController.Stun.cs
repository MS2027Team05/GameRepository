/// <summary>
/// スタン状態の表示は共通の同期状態と再生処理で管理します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	public bool IsStunPlaying => Current(EPlayerAnimationChannel.Stun) == EPlayerAnimation.Stun && !IsRespawning;
}
