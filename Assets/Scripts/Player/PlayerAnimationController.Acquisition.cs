using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 取得専用レイヤーの段階・開始時刻を同期し、通常移動と取得の表示を分離します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	private struct AcquisitionState : INetworkSerializable, IEquatable<AcquisitionState>
	{
		public EBallAcquisitionPhase m_Phase;
		public double m_StartedAt;
		public uint m_Version;
		public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
		{
			serializer.SerializeValue(ref m_Phase);
			serializer.SerializeValue(ref m_StartedAt);
			serializer.SerializeValue(ref m_Version);
		}
		public bool Equals(AcquisitionState other) => m_Phase == other.m_Phase &&
			m_StartedAt.Equals(other.m_StartedAt) && m_Version == other.m_Version;
	}

	private static readonly int[] m_AcquisitionHashes =
	{
		0, Animator.StringToHash("Catch Layer.Lift_Up"), Animator.StringToHash("Catch Layer.Catch"),
		Animator.StringToHash("Catch Layer.Ultra_Get_Set"), Animator.StringToHash("Catch Layer.Ultra_Get_Charge"),
		Animator.StringToHash("Catch Layer.Ultra_Get_Lock"), Animator.StringToHash("Catch Layer.Ultra_Get_Shot"),
		Animator.StringToHash("Catch Layer.Ultra_Get_Running"), Animator.StringToHash("Catch Layer.Ultra_Get_Contain")
	};
	[Header("ボール取得アニメーション")]
	[SerializeField] private BallAcquisitionAnimationSettings m_AcquisitionSettings;
	private readonly NetworkVariable<AcquisitionState> m_AcquisitionState = new NetworkVariable<AcquisitionState>(
		default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private AcquisitionState m_LocalAcquisitionState;
	private bool m_UltraChargeFull;
	private bool m_UltraShotRaised;
	private bool[] m_AcquisitionPlayerWasActive;
	private bool[] m_AcquisitionTentacleWasActive;
	private int m_ServerPullPoseFrame = -1;
	private EBallAcquisitionPhase m_ServerPullPosePhase;
	private double m_ServerPullPoseStartedAt;

	public event Action UltraShotCompleted;
	public BallAcquisitionAnimationSettings AcquisitionSettings => m_AcquisitionSettings;
	public EBallAcquisitionPhase AcquisitionPhase => m_LocalAcquisitionState.m_Phase;
	public bool IsAcquisitionActive => AcquisitionPhase != EBallAcquisitionPhase.None;
	public bool IsAcquisitionBusy => AcquisitionPhase == EBallAcquisitionPhase.LiftUp ||
		AcquisitionPhase == EBallAcquisitionPhase.Catch || (byte)AcquisitionPhase >= (byte)EBallAcquisitionPhase.Shot;
	private double AcquisitionElapsed => Math.Max(0d, SpecialMoveTime - m_LocalAcquisitionState.m_StartedAt);

	private void InitializeAcquisitionAnimation()
	{
		m_AcquisitionPlayerWasActive = new bool[m_Animators != null ? m_Animators.Length : 0];
		m_AcquisitionTentacleWasActive = new bool[m_TentacleAnimators != null ? m_TentacleAnimators.Length : 0];
	}

	public bool BeginUltraSet()
	{
		m_UltraChargeFull = false;
		return PlayAcquisitionStage(EBallAcquisitionPhase.Set, SpecialMoveTime);
	}

	public bool BeginUltraShot() => PlayAcquisitionStage(EBallAcquisitionPhase.Shot, SpecialMoveTime);

	public void SetUltraChargeFull(bool full)
	{
		m_UltraChargeFull = full;
		if (CanControlThrow && AcquisitionPhase == EBallAcquisitionPhase.Charge && full)
			PlayAcquisitionStage(EBallAcquisitionPhase.Lock, SpecialMoveTime);
	}

	public void CancelAcquisitionCharge()
	{
		if ((byte)AcquisitionPhase >= (byte)EBallAcquisitionPhase.Set && (byte)AcquisitionPhase <= (byte)EBallAcquisitionPhase.Lock)
			CancelAcquisitionAnimation();
	}

	public void EndUltraShotWithoutPull()
	{
		if (AcquisitionPhase == EBallAcquisitionPhase.Shot) CancelAcquisitionAnimation();
	}

	public void CancelAcquisitionAnimation()
	{
		if (CanControlThrow && IsAcquisitionActive) PlayAcquisitionStage(EBallAcquisitionPhase.None, SpecialMoveTime);
	}

	public bool PlayAcquisitionStage(EBallAcquisitionPhase phase, double startedAt)
	{
		if (!CanControlThrow) return false;
		if (phase != EBallAcquisitionPhase.None &&
			(IsRespawning || m_AcquisitionSettings == null || !m_AcquisitionSettings.IsConfigured ||
				m_PlayerController != null && (!m_PlayerController.CanPerformActions || m_PlayerController.IsStunned))) return false;
		if (AcquisitionPhase == phase && m_LocalAcquisitionState.m_StartedAt.Equals(startedAt)) return true;
		AcquisitionState state = new AcquisitionState
		{
			m_Phase = phase,
			m_StartedAt = startedAt,
			m_Version = m_LocalAcquisitionState.m_Version + 1
		};
		if (IsSpawned) m_AcquisitionState.Value = state;
		else ApplyAcquisitionState(state);
		return true;
	}

	private void HandleAcquisitionChanged(AcquisitionState previous, AcquisitionState current) => ApplyAcquisitionState(current);

	private void ApplyAcquisitionState(AcquisitionState state)
	{
		if (state.m_Phase != EBallAcquisitionPhase.None &&
			(IsRespawning || IsBeforeLastRespawn(state.m_StartedAt))) return;
		m_LocalAcquisitionState = state;
		m_UltraShotRaised = false;
		SampleAcquisitionPose(state.m_Phase, state.m_StartedAt);
	}

	private void UpdateAcquisitionAnimation()
	{
		if (!IsAcquisitionActive || m_AcquisitionSettings == null || !CanControlThrow) return;
		double duration = m_AcquisitionSettings.GetDuration(AcquisitionPhase);
		if (AcquisitionElapsed < duration) return;
		double end = m_LocalAcquisitionState.m_StartedAt + duration;
		switch (AcquisitionPhase)
		{
			case EBallAcquisitionPhase.Set:
				PlayAcquisitionStage(m_UltraChargeFull ? EBallAcquisitionPhase.Lock : EBallAcquisitionPhase.Charge, end);
				break;
			case EBallAcquisitionPhase.Contain:
				PlayAcquisitionStage(EBallAcquisitionPhase.Catch, end);
				break;
			case EBallAcquisitionPhase.LiftUp:
			case EBallAcquisitionPhase.Catch:
				CancelAcquisitionAnimation();
				break;
			case EBallAcquisitionPhase.Shot when !m_UltraShotRaised:
				m_UltraShotRaised = true;
				UltraShotCompleted?.Invoke();
				break;
		}
	}

	/// <summary>
	/// サーバーが引き寄せ先のジョイントを求める際にも、同じ段階・経過位置で姿勢を評価します。
	/// </summary>
	public void SampleAcquisitionPose(EBallAcquisitionPhase phase, double startedAt)
	{
		if (m_AcquisitionSettings != null)
		{
			double duration = m_AcquisitionSettings.GetDuration(phase);
			if (phase == EBallAcquisitionPhase.LiftUp && SpecialMoveTime - startedAt >= duration)
				phase = EBallAcquisitionPhase.None;
			if (phase == EBallAcquisitionPhase.Contain && SpecialMoveTime - startedAt >= duration)
			{
				phase = EBallAcquisitionPhase.Catch;
				startedAt += duration;
			}
			if (phase == EBallAcquisitionPhase.Catch && SpecialMoveTime - startedAt >= m_AcquisitionSettings.GetDuration(phase))
				phase = EBallAcquisitionPhase.None;
		}
		ApplyAcquisitionToModels(m_Animators, m_AcquisitionPlayerWasActive, false, phase, startedAt, false);
		ApplyAcquisitionToModels(m_TentacleAnimators, m_AcquisitionTentacleWasActive, true, phase, startedAt, false);
	}

	public void SampleServerPullPose(EBallAcquisitionPhase phase, double startedAt)
	{
		m_ServerPullPoseFrame = Time.frameCount;
		m_ServerPullPosePhase = phase;
		m_ServerPullPoseStartedAt = startedAt;
		SampleAcquisitionPose(phase, startedAt);
	}

	private void UpdateAcquisitionModelActivation()
	{
		if (IsServer && m_ServerPullPoseFrame == Time.frameCount)
		{
			SampleAcquisitionPose(m_ServerPullPosePhase, m_ServerPullPoseStartedAt);
			return;
		}
		if (IsAcquisitionActive)
		{
			SampleAcquisitionPose(AcquisitionPhase, m_LocalAcquisitionState.m_StartedAt);
			return;
		}
		ApplyAcquisitionToModels(m_Animators, m_AcquisitionPlayerWasActive, false, AcquisitionPhase, m_LocalAcquisitionState.m_StartedAt, true);
		ApplyAcquisitionToModels(m_TentacleAnimators, m_AcquisitionTentacleWasActive, true, AcquisitionPhase, m_LocalAcquisitionState.m_StartedAt, true);
	}

	private void ApplyAcquisitionToModels(Animator[] models, bool[] previouslyActive, bool tentacle,
		EBallAcquisitionPhase phase, double startedAt, bool onlyNew)
	{
		if (models == null) return;
		for (int index = 0; index < models.Length; index++)
		{
			Animator actor = models[index];
			bool active = IsAnimatorActive(actor);
			if (active && (!onlyNew || !previouslyActive[index]))
			{
				int layer = actor.GetLayerIndex("Catch Layer");
				if (layer >= 0)
				{
					bool enabled = !IsRespawning && phase != EBallAcquisitionPhase.None &&
						m_AcquisitionSettings != null && (!tentacle || (byte)phase >= (byte)EBallAcquisitionPhase.Set);
					actor.SetLayerWeight(layer, enabled ? 1f : 0f);
					if (enabled && actor.HasState(layer, m_AcquisitionHashes[(int)phase]))
					{
						double elapsed = Math.Max(0d, SpecialMoveTime - startedAt);
						float duration = m_AcquisitionSettings.GetDuration(phase);
						float normalized = duration > 0f ? (float)elapsed / duration : 0f;
						bool loop = phase == EBallAcquisitionPhase.Charge || phase == EBallAcquisitionPhase.Lock || phase == EBallAcquisitionPhase.Running;
						actor.Play(m_AcquisitionHashes[(int)phase], layer, loop ? normalized : Mathf.Clamp01(normalized));
					}
					actor.Update(0f);
				}
			}
			previouslyActive[index] = active;
		}
	}

	private void ResetLocalAcquisitionAnimation()
	{
		m_LocalAcquisitionState = default;
		m_ServerPullPoseFrame = -1;
		m_UltraShotRaised = false;
		SampleAcquisitionPose(EBallAcquisitionPhase.None, SpecialMoveTime);
	}
}
