using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 復帰モーションの開始時刻を同期し、再生完了と待機への復帰を管理します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	private struct RespawnAnimationState : INetworkSerializable, IEquatable<RespawnAnimationState>
	{
		public double m_StartedAt;
		public uint m_Version;

		public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
		{
			serializer.SerializeValue(ref m_StartedAt);
			serializer.SerializeValue(ref m_Version);
		}

		public bool Equals(RespawnAnimationState other)
		{
			return m_StartedAt.Equals(other.m_StartedAt) && m_Version == other.m_Version;
		}
	}

	private static readonly int m_RespawnHash = Animator.StringToHash("Base Layer.Respawn");
	[Header("復帰アニメーション")]
	[SerializeField] private AnimationClip m_RespawnClip;
	private readonly NetworkVariable<RespawnAnimationState> m_RespawnState = new NetworkVariable<RespawnAnimationState>(
		default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private RespawnAnimationState m_LocalRespawnState;
	private bool[] m_RespawnModelsWereActive;

	/// <summary>
	/// 復帰モーションに合わせて行動制限を更新するための通知です。
	/// </summary>
	public event Action RespawnAnimationChanged;
	public bool IsRespawning { get; private set; }
	private double RespawnElapsed => Math.Max(0d, SpecialMoveTime - m_LocalRespawnState.m_StartedAt);
	private bool IsWithinRespawnDuration => m_LocalRespawnState.m_Version != 0 && m_RespawnClip != null &&
		m_RespawnClip.length > 0f && RespawnElapsed < m_RespawnClip.length;

	private void InitializeRespawnAnimation()
	{
		m_RespawnModelsWereActive = new bool[m_Animators != null ? m_Animators.Length : 0];
	}

	/// <summary>
	/// Ownerで移動・投球・特殊移動を解除し、全端末で復帰モーションを開始します。
	/// </summary>
	public void ResetForRespawn()
	{
		if (IsSpawned && !IsOwner) return;
		CancelThrowAnimation();
		CancelSpecialMoveAnimation();
		CancelAcquisitionAnimation();
		if (IsSpawned) m_IsMoving.Value = false;
		else m_LocalIsMoving = false;
		RespawnAnimationState state = new RespawnAnimationState
		{
			m_StartedAt = SpecialMoveTime,
			m_Version = m_LocalRespawnState.m_Version + 1
		};
		if (IsSpawned) m_RespawnState.Value = state;
		else ApplyRespawnState(state);
	}

	private void HandleRespawnChanged(RespawnAnimationState previousValue, RespawnAnimationState newValue)
	{
		ApplyRespawnState(newValue);
	}

	private void ApplyRespawnState(RespawnAnimationState state)
	{
		m_LocalRespawnState = state;
		m_LocalSpecialMoveState = default;
		ResetLocalAcquisitionAnimation();
		ResetLocalStunAnimation();
		m_LocalIsMoving = false;
		ResetAnimators();
		IsRespawning = IsWithinRespawnDuration;
		if (m_RespawnClip == null) Debug.LogWarning("復帰アニメーションのクリップを設定してください。", this);
		if (m_Animators != null)
		{
			for (int index = 0; index < m_Animators.Length; index++)
			{
				bool active = IsAnimatorActive(m_Animators[index]);
				if (active) ApplyRespawnToAnimator(m_Animators[index]);
				m_RespawnModelsWereActive[index] = active;
			}
		}
		RefreshLandingRecoveryState();
		RespawnAnimationChanged?.Invoke();
	}

	private void UpdateRespawnAnimation()
	{
		if (!IsRespawning || IsWithinRespawnDuration) return;
		IsRespawning = false;
		if (m_Animators != null)
		{
			foreach (Animator animator in m_Animators)
			{
				if (IsAnimatorActive(animator)) ApplyRespawnToAnimator(animator);
			}
		}
		// 待機姿勢を評価してから入力と物理制御の再開を通知します。
		RespawnAnimationChanged?.Invoke();
	}

	private void UpdateRespawnModelActivation()
	{
		if (m_Animators == null) return;
		for (int index = 0; index < m_Animators.Length; index++)
		{
			bool active = IsAnimatorActive(m_Animators[index]);
			if (IsRespawning && active && !m_RespawnModelsWereActive[index]) ApplyRespawnToAnimator(m_Animators[index]);
			m_RespawnModelsWereActive[index] = active;
		}
	}

	private void ApplyRespawnToAnimator(Animator animator)
	{
		int state = IsRespawning ? m_RespawnHash : m_IdleHash;
		if (!animator.HasState(0, state)) return;
		animator.SetBool(m_IsMovingHash, false);
		float normalized = IsRespawning ? Mathf.Clamp01((float)(RespawnElapsed / m_RespawnClip.length)) : 0f;
		animator.Play(state, 0, normalized);
		animator.Update(0f);
	}

	private bool IsBeforeLastRespawn(double startedAt)
	{
		return m_LocalRespawnState.m_Version != 0 && startedAt < m_LocalRespawnState.m_StartedAt;
	}
}
