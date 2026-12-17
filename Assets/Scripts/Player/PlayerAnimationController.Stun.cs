/// <summary>
/// スタン状態の表示は共通の同期状態と再生処理で管理します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	public bool IsStunPlaying => Current(EPlayerAnimationChannel.Stun) == EPlayerAnimation.Stun && !IsRespawning;

	/// <summary>
	/// 表示開始からの経過秒数を同期済みの開始時刻から取得します。
	/// </summary>
	public bool TryGetStunElapsed(out double elapsed)
	{
		bool isPlaying = IsStunPlaying;
		elapsed = isPlaying ? State(EPlayerAnimationChannel.Stun).Elapsed(AnimationTime) : 0d;
		return isPlaying;
	}
}
