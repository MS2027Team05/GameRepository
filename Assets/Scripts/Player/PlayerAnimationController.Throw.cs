using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 投球専用レイヤーの再生、手離れ通知、他端末への再生段階の同期を担当します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	private enum EThrowPhase : byte
	{
		None,
		Set,
		Play
	}

	private struct ThrowState : INetworkSerializable, IEquatable<ThrowState>
	{
		public EThrowPhase m_Phase;
		public double m_StartedAt;
		public uint m_Version;

		public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
		{
			serializer.SerializeValue(ref m_Phase);
			serializer.SerializeValue(ref m_StartedAt);
			serializer.SerializeValue(ref m_Version);
		}

		public bool Equals(ThrowState other)
		{
			return m_Phase == other.m_Phase && m_StartedAt.Equals(other.m_StartedAt) && m_Version == other.m_Version;
		}
	}

	private static readonly int m_ThrowSetHash = Animator.StringToHash("Throw Layer.Throw_Set");
	private static readonly int m_ThrowPlayHash = Animator.StringToHash("Throw Layer.Throw_Play");
	[Header("投球アニメーション")]
	[SerializeField] private ThrowAnimationSettings m_ThrowAnimationSettings;
	private readonly NetworkVariable<ThrowState> m_ThrowState = new NetworkVariable<ThrowState>(
		default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private ThrowState m_LocalThrowState;
	private bool m_ThrowReleaseRaised;
	private bool[] m_ThrowModelsWereActive;

	/// <summary>
	/// Ownerの投球が設定された手離れ位置に到達した際、一度だけ通知します。
	/// </summary>
	public event Action ThrowReleaseReached;
	public bool IsThrowAiming => m_LocalThrowState.m_Phase == EThrowPhase.Set;
	public bool IsThrowPlaying => m_LocalThrowState.m_Phase == EThrowPhase.Play &&
		m_ThrowAnimationSettings != null && ThrowElapsed < m_ThrowAnimationSettings.PlayDuration;
	private bool CanControlThrow => !IsSpawned || IsOwner;
	private double ThrowElapsed => Math.Max(0d, SpecialMoveTime - m_LocalThrowState.m_StartedAt);

	private void InitializeThrowAnimation()
	{
		m_ThrowModelsWereActive = new bool[m_Animators != null ? m_Animators.Length : 0];
	}

	public bool BeginThrowSet()
	{
		if (!CanStartThrow() || IsThrowPlaying) return false;
		SetThrowPhase(EThrowPhase.Set);
		return true;
	}

	public bool BeginThrowPlay()
	{
		if (!CanStartThrow() || IsThrowPlaying) return false;
		SetThrowPhase(EThrowPhase.Play);
		return true;
	}

	public void CancelThrowAnimation()
	{
		if (CanControlThrow && m_LocalThrowState.m_Phase != EThrowPhase.None) SetThrowPhase(EThrowPhase.None);
	}

	private bool CanStartThrow()
	{
		if (IsRespawning || IsAcquisitionActive || !CanControlThrow || m_ThrowAnimationSettings == null || !m_ThrowAnimationSettings.IsConfigured) return false;
		Animator animator = GetActivePlayerAnimator();
		if (animator == null) return false;
		int layer = animator.GetLayerIndex("Throw Layer");
		return layer >= 0 && animator.HasState(layer, m_ThrowSetHash) && animator.HasState(layer, m_ThrowPlayHash);
	}

	private void SetThrowPhase(EThrowPhase phase)
	{
		if (!CanControlThrow) return;
		ThrowState state = new ThrowState
		{
			m_Phase = phase,
			m_StartedAt = SpecialMoveTime,
			m_Version = m_LocalThrowState.m_Version + 1
		};
		if (IsSpawned) m_ThrowState.Value = state;
		else ApplyThrowState(state);
	}

	private void HandleThrowChanged(ThrowState previousValue, ThrowState newValue)
	{
		ApplyThrowState(newValue);
	}

	private void ApplyThrowState(ThrowState state)
	{
		if (state.m_Phase != EThrowPhase.None && (IsRespawning || IsBeforeLastRespawn(state.m_StartedAt))) return;
		m_LocalThrowState = state;
		m_ThrowReleaseRaised = false;
		ApplyThrowAnimationToActiveModels();
	}

	private void UpdateThrowAnimation()
	{
		if (m_LocalThrowState.m_Phase == EThrowPhase.None || m_ThrowAnimationSettings == null) return;
		if (CanControlThrow && m_LocalThrowState.m_Phase == EThrowPhase.Set &&
			(m_BallCarrier == null || !m_BallCarrier.HasBall))
		{
			CancelThrowAnimation();
			return;
		}
		if (m_LocalThrowState.m_Phase != EThrowPhase.Play) return;
		if (!m_ThrowReleaseRaised && ThrowElapsed >= m_ThrowAnimationSettings.ReleaseDelay)
		{
			m_ThrowReleaseRaised = true;
			// 通常のAnimator評価より先に発射しても、所持ジョイントを手離れフレームに合わせます。
			ApplyThrowAnimationToActiveModels(m_ThrowAnimationSettings.ReleaseDelay);
			if (CanControlThrow) ThrowReleaseReached?.Invoke();
			ApplyThrowAnimationToActiveModels();
		}
		if (m_LocalThrowState.m_Phase == EThrowPhase.Play && ThrowElapsed >= m_ThrowAnimationSettings.PlayDuration)
		{
			if (CanControlThrow) SetThrowPhase(EThrowPhase.None);
			else ApplyThrowAnimationToActiveModels();
		}
	}

	private void ApplyThrowAnimationToActiveModels(double? elapsedOverride = null)
	{
		if (m_Animators == null) return;
		for (int i = 0; i < m_Animators.Length; i++)
		{
			bool active = IsAnimatorActive(m_Animators[i]);
			if (active) ApplyThrowToAnimator(m_Animators[i], elapsedOverride);
			m_ThrowModelsWereActive[i] = active;
		}
	}

	private void UpdateThrowModelActivation()
	{
		if (m_Animators == null) return;
		for (int i = 0; i < m_Animators.Length; i++)
		{
			bool active = IsAnimatorActive(m_Animators[i]);
			if (active && !m_ThrowModelsWereActive[i]) ApplyThrowToAnimator(m_Animators[i]);
			m_ThrowModelsWereActive[i] = active;
		}
	}

	private void ApplyThrowToAnimator(Animator animator, double? elapsedOverride = null)
	{
		int layer = animator.GetLayerIndex("Throw Layer");
		if (layer < 0) return;
		double elapsed = elapsedOverride ?? ThrowElapsed;
		bool finished = m_LocalThrowState.m_Phase == EThrowPhase.Play &&
			m_ThrowAnimationSettings != null && elapsed > m_ThrowAnimationSettings.PlayDuration;
		if (IsRespawning || m_LocalThrowState.m_Phase == EThrowPhase.None || m_ThrowAnimationSettings == null || finished)
		{
			animator.SetLayerWeight(layer, 0f);
			animator.Update(0f);
			return;
		}
		bool isSet = m_LocalThrowState.m_Phase == EThrowPhase.Set;
		float duration = isSet ? m_ThrowAnimationSettings.SetDuration : m_ThrowAnimationSettings.PlayDuration;
		float normalized = duration > 0f ? Mathf.Clamp01((float)elapsed / duration) : 0f;
		animator.SetLayerWeight(layer, 1f);
		animator.Play(isSet ? m_ThrowSetHash : m_ThrowPlayHash, layer, normalized);
		// レイヤーを指定して再生位置を合わせ、移動用レイヤーの時間を進めないようにします。
		animator.Update(0f);
	}

	private void ResetLocalThrowAnimation()
	{
		m_LocalThrowState = default;
		m_ThrowReleaseRaised = false;
		ApplyThrowAnimationToActiveModels();
	}
}
