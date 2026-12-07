using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 実際のスタン状態に専用レイヤーを連動させ、開始時刻と解除を同期します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	private struct StunAnimationState : INetworkSerializable, IEquatable<StunAnimationState>
	{
		public bool m_Active;
		public double m_StartedAt;
		public uint m_Version;

		public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
		{
			serializer.SerializeValue(ref m_Active);
			serializer.SerializeValue(ref m_StartedAt);
			serializer.SerializeValue(ref m_Version);
		}

		public bool Equals(StunAnimationState other) => m_Active == other.m_Active &&
			m_StartedAt.Equals(other.m_StartedAt) && m_Version == other.m_Version;
	}

	private static readonly int m_StunHash = Animator.StringToHash("Stun Layer.Stun");
	[Header("スタンアニメーション")]
	[SerializeField] private AnimationClip m_StunClip;
	private readonly NetworkVariable<StunAnimationState> m_StunState = new NetworkVariable<StunAnimationState>(
		default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private StunAnimationState m_LocalStunState;
	private bool[] m_StunModelsWereActive;

	public bool IsStunPlaying => m_LocalStunState.m_Active && !IsRespawning;

	private void InitializeStunAnimation()
	{
		m_StunModelsWereActive = new bool[m_Animators != null ? m_Animators.Length : 0];
	}

	private void UpdateStunAnimation()
	{
		if (!CanControlThrow || m_PlayerController == null) return;
		bool active = m_PlayerController.IsStunned && !IsRespawning;
		if (active == m_LocalStunState.m_Active && (!IsSpawned || active == m_StunState.Value.m_Active)) return;
		StunAnimationState state = new StunAnimationState
		{
			m_Active = active,
			m_StartedAt = SpecialMoveTime,
			m_Version = m_LocalStunState.m_Version + 1
		};
		if (IsSpawned) m_StunState.Value = state;
		else ApplyStunState(state);
	}

	private void HandleStunChanged(StunAnimationState previous, StunAnimationState current) => ApplyStunState(current);

	private void ApplyStunState(StunAnimationState state)
	{
		if (state.m_Active && (IsRespawning || IsBeforeLastRespawn(state.m_StartedAt))) return;
		m_LocalStunState = state;
		ApplyStunToModels(true);
	}

	private void UpdateStunModelActivation() => ApplyStunToModels(false);

	private void ApplyStunToModels(bool resample)
	{
		if (m_Animators == null) return;
		for (int index = 0; index < m_Animators.Length; index++)
		{
			Animator actor = m_Animators[index];
			bool active = IsAnimatorActive(actor);
			if (active)
			{
				int layer = actor.GetLayerIndex("Stun Layer");
				if (layer >= 0)
				{
					bool enabled = IsStunPlaying && m_StunClip != null && m_StunClip.length > 0f && actor.HasState(layer, m_StunHash);
					float weight = enabled ? 1f : 0f;
					bool changed = actor.GetLayerWeight(layer) != weight;
					bool sample = enabled && (resample || !m_StunModelsWereActive[index] ||
						actor.GetCurrentAnimatorStateInfo(layer).fullPathHash != m_StunHash);
					actor.SetLayerWeight(layer, weight);
					if (sample)
					{
						float normalized = (float)(Math.Max(0d, SpecialMoveTime - m_LocalStunState.m_StartedAt) / m_StunClip.length);
						actor.Play(m_StunHash, layer, normalized);
					}
					if (changed || sample || resample) actor.Update(0f);
				}
			}
			m_StunModelsWereActive[index] = active;
		}
	}

	private void ResetLocalStunAnimation()
	{
		m_LocalStunState = default;
		ApplyStunToModels(true);
	}
}
