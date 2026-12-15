/// <summary>
/// 全動作共通の再生位置通知と終了通知を一度だけ発行します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	private void UpdateAnimationNotifications()
	{
		for (int index = 0; index < m_States.Length; index++)
			NotifyAnimationProgress((EPlayerAnimationChannel)index, m_States[index]);
	}
	private void NotifyAnimationProgress(EPlayerAnimationChannel channel, PlayerAnimationState state)
	{
		int index = (int)channel;
		PlayerAnimationDefinition definition = Definition(state.m_Animation);
		if (definition == null) return;
		if (!m_Notifications[index].m_State.Equals(state))
			m_Notifications[index] = new NotificationState { m_State = state };
		if (definition.NotifyFrame > 0 && !m_Notifications[index].m_MarkerRaised && state.Elapsed(AnimationTime) >= definition.NotifyDelay)
		{
			m_Notifications[index].m_MarkerRaised = true;
			// 通知位置の姿勢を評価してからゲーム側へ伝えます。
			SampleChannel(channel, state, state.m_StartedAt + definition.NotifyDelay);
			if (state.m_Animation == EPlayerAnimation.ThrowPlay) TraceOwnerThrowMarker(state, definition);
			AnimationMarkerReached?.Invoke(channel, state.m_Animation);
			if (state.m_Animation == EPlayerAnimation.ThrowPlay) ThrowReleaseReached?.Invoke();
			RenderAnimations(true);
		}
		if (!State(channel).Equals(state)) return;
		if (state.IsComplete(definition, AnimationTime) && !m_Notifications[index].m_CompletionRaised)
		{
			m_Notifications[index].m_CompletionRaised = true;
			AnimationCompleted?.Invoke(channel, state.m_Animation);
			if (state.m_Animation == EPlayerAnimation.UltraShot) UltraShotCompleted?.Invoke();
		}
	}
}
