using System;
using Unity.Netcode;

public enum EPlayerAnimationChannel : byte { Locomotion, SpecialMove, Throw, Acquisition, Respawn, Stun }

/// <summary>
/// 全チャンネル共通の同期形式。同じ動作の再開始も版番号で識別します。
/// </summary>
public struct PlayerAnimationState : INetworkSerializable, IEquatable<PlayerAnimationState>
{
	public EPlayerAnimation m_Animation;
	public double m_StartedAt;
	public uint m_Version;
	public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
	{
		serializer.SerializeValue(ref m_Animation);
		serializer.SerializeValue(ref m_StartedAt);
		serializer.SerializeValue(ref m_Version);
	}
	public bool Equals(PlayerAnimationState other) => m_Animation == other.m_Animation && m_StartedAt.Equals(other.m_StartedAt) && m_Version == other.m_Version;
	public double Elapsed(double now) => Math.Max(0d, now - m_StartedAt);
	public bool IsComplete(PlayerAnimationDefinition definition, double now, bool hasBall = false) =>
		definition != null && !definition.Loop && Elapsed(now) >= definition.GetDuration(hasBall);
	public PlayerAnimationState Resolve(PlayerAnimationCatalog catalog, double now, bool hasBall = false)
	{
		PlayerAnimationState state = this;
		// 遅延受信時にも短い連続モーションを完了位置まで辿ります。
		for (int index = 0; index < 8 && state.m_Animation != EPlayerAnimation.None; index++)
		{
			PlayerAnimationDefinition definition = catalog != null ? catalog.Get(state.m_Animation) : null;
			if (!state.IsComplete(definition, now, hasBall) || definition.Completion == EPlayerAnimationCompletion.Hold) break;
			state.m_StartedAt += definition.GetDuration(hasBall);
			state.m_Animation = definition.Completion == EPlayerAnimationCompletion.Next ? definition.NextAnimation : EPlayerAnimation.None;
		}
		return state;
	}
}
