/// <summary>
/// 射出位置を取得する間だけ、投球レイヤーを手離れ姿勢に合わせます。
/// アニメーションの同期状態や通知済みフラグは変更しません。
/// </summary>
public sealed partial class PlayerAnimationController
{
	internal uint ThrowVersion => State(EPlayerAnimationChannel.Throw).m_Version;

	internal bool HasReachedThrowRelease
	{
		get
		{
			if (!IsThrowPlaying || IsRespawning || IsStunPlaying || IsAcquisitionActive) return false;
			PlayerAnimationDefinition definition = Definition(EPlayerAnimation.ThrowPlay);
			return definition != null && definition.NotifyDelay > 0f &&
				State(EPlayerAnimationChannel.Throw).Elapsed(AnimationTime) >= definition.NotifyDelay;
		}
	}

	internal bool TrySampleThrowRelease()
	{
		PlayerAnimationDefinition definition = Definition(EPlayerAnimation.ThrowPlay);
		if (m_Playback == null || definition == null || definition.NotifyDelay <= 0f) return false;

		// 予約がモーションの同期より先に届いた場合も、同じクリップの通知位置を評価します。
		PlayerAnimationState pose = new PlayerAnimationState { m_Animation = EPlayerAnimation.ThrowPlay };
		SampleChannel(EPlayerAnimationChannel.Throw, pose, definition.NotifyDelay);
		return true;
	}

	/// <summary>
	/// 射出後は同期済みの再生時刻に戻し、フォロースルーを継続します。
	/// </summary>
	internal void RestoreThrowPose()
	{
		SampleChannel(EPlayerAnimationChannel.Throw, State(EPlayerAnimationChannel.Throw), AnimationTime);
	}
}
