using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 共通状態の受付・同期と動作間の調停を担当し、描画は共通プレイヤーへ委託します。
/// </summary>
public sealed partial class PlayerAnimationController : NetworkBehaviour
{
	[Header("参照")]
	[SerializeField] private Animator[] m_Animators;
	[SerializeField] private Animator[] m_TentacleAnimators;
	[SerializeField] private PlayerSurfaceMover m_SurfaceMover;
	[SerializeField] private PlayerController m_PlayerController;
	[SerializeField] private PlayerAnimationCatalog m_AnimationCatalog;
	[SerializeField] private PlayerLandingContactDetector m_LandingContact;
	[SerializeField] private BallAcquisitionAnimationSettings m_AcquisitionSettings;
	[Header("移動判定")]
	[SerializeField] private float m_MoveSpeedThreshold;

	private readonly NetworkVariable<PlayerAnimationState> m_LocomotionState = new NetworkVariable<PlayerAnimationState>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private readonly NetworkVariable<PlayerAnimationState> m_SpecialMoveState = new NetworkVariable<PlayerAnimationState>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private readonly NetworkVariable<PlayerAnimationState> m_ThrowState = new NetworkVariable<PlayerAnimationState>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private readonly NetworkVariable<PlayerAnimationState> m_AcquisitionState = new NetworkVariable<PlayerAnimationState>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private readonly NetworkVariable<PlayerAnimationState> m_RespawnState = new NetworkVariable<PlayerAnimationState>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private readonly NetworkVariable<PlayerAnimationState> m_StunState = new NetworkVariable<PlayerAnimationState>(default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private readonly PlayerAnimationState[] m_States = new PlayerAnimationState[6];
	private PlayerAnimationPlayback[] m_Playback;
	private IBallCarrier m_BallCarrier;
	private IStunnable m_Stunnable;
	private double m_LastRespawnStartedAt = double.NegativeInfinity;
	private bool m_RespawnWasActive;
	private bool m_LandingRecoveryWasActive;
	private bool m_UltraChargeFull;
	private struct NotificationState { public PlayerAnimationState m_State; public bool m_MarkerRaised; public bool m_CompletionRaised; }
	private readonly NotificationState[] m_Notifications = new NotificationState[6];
	private int m_ServerPullPoseFrame = -1;
	private PlayerAnimationState m_ServerPullPose;

	public event Action ThrowReleaseReached;
	public event Action UltraShotCompleted;
	public event Action RespawnAnimationChanged;
	public event Action LandingRecoveryChanged;
	public event Action<EPlayerAnimationChannel, EPlayerAnimation> AnimationMarkerReached;
	public event Action<EPlayerAnimationChannel, EPlayerAnimation> AnimationCompleted;
	public PlayerAnimationCatalog AnimationCatalog => m_AnimationCatalog;
	public BallAcquisitionAnimationSettings AcquisitionSettings => m_AcquisitionSettings;
	private bool CanControlAnimation => !IsSpawned || IsOwner;
	private double AnimationTime => IsSpawned ? NetworkManager.ServerTime.Time : Time.timeAsDouble;
	private PlayerAnimationState State(EPlayerAnimationChannel channel) => m_States[(int)channel];
	private EPlayerAnimation Current(EPlayerAnimationChannel channel) => State(channel).m_Animation;
	private PlayerAnimationDefinition Definition(EPlayerAnimation animation) => m_AnimationCatalog != null ? m_AnimationCatalog.Get(animation) : null;
	private bool HasAnimationBall => m_BallCarrier != null && m_BallCarrier.HasBall;
	public bool IsMoving => Current(EPlayerAnimationChannel.Locomotion) == EPlayerAnimation.Run || Current(EPlayerAnimationChannel.Locomotion) == EPlayerAnimation.RunBall;

	private void Awake()
	{
		m_BallCarrier = GetComponent<IBallCarrier>();
		m_Stunnable = GetComponent<IStunnable>();
		m_StepGround = GetComponent<IGroundDetector>();
		m_StepCapsule = GetComponent<CapsuleCollider>();
		m_AimInputReceiver = GetComponent<PlayerInputReceiver>();
		if (m_SurfaceMover == null) m_SurfaceMover = GetComponent<PlayerSurfaceMover>();
		if (m_PlayerController == null) m_PlayerController = GetComponent<PlayerController>();
		if (m_LandingContact == null) m_LandingContact = GetComponent<PlayerLandingContactDetector>();
		int bodyCount = m_Animators != null ? m_Animators.Length : 0;
		int tentacleCount = m_TentacleAnimators != null ? m_TentacleAnimators.Length : 0;
		m_Playback = new PlayerAnimationPlayback[bodyCount + tentacleCount];
		for (int index = 0; index < bodyCount; index++) m_Playback[index] = new PlayerAnimationPlayback(m_Animators[index], false);
		for (int index = 0; index < tentacleCount; index++) m_Playback[bodyCount + index] = new PlayerAnimationPlayback(m_TentacleAnimators[index], true);
	}

	public override void OnNetworkSpawn()
	{
		ResetAimBlend();
		m_LocomotionState.OnValueChanged += HandleLocomotionChanged;
		m_SpecialMoveState.OnValueChanged += HandleSpecialMoveChanged;
		m_ThrowState.OnValueChanged += HandleThrowChanged;
		m_AcquisitionState.OnValueChanged += HandleAcquisitionChanged;
		m_RespawnState.OnValueChanged += HandleRespawnChanged;
		m_StunState.OnValueChanged += HandleStunChanged;
		if (m_RespawnState.Value.m_Version != 0) m_LastRespawnStartedAt = m_RespawnState.Value.m_StartedAt;
		for (int index = 0; index < m_States.Length; index++) ApplyState((EPlayerAnimationChannel)index, NetworkState((EPlayerAnimationChannel)index).Value);
		RenderAnimations(true);
	}

	public override void OnNetworkDespawn()
	{
		m_LocomotionState.OnValueChanged -= HandleLocomotionChanged;
		m_SpecialMoveState.OnValueChanged -= HandleSpecialMoveChanged;
		m_ThrowState.OnValueChanged -= HandleThrowChanged;
		m_AcquisitionState.OnValueChanged -= HandleAcquisitionChanged;
		m_RespawnState.OnValueChanged -= HandleRespawnChanged;
		m_StunState.OnValueChanged -= HandleStunChanged;
		Array.Clear(m_States, 0, m_States.Length);
		Array.Clear(m_Notifications, 0, m_Notifications.Length);
		m_LastRespawnStartedAt = double.NegativeInfinity;
		m_ServerPullPoseFrame = -1;
		ResetAimBlend();
		RenderAnimations(true); RefreshRestrictions();
	}

	private NetworkVariable<PlayerAnimationState> NetworkState(EPlayerAnimationChannel channel) => channel switch
	{
		EPlayerAnimationChannel.Locomotion => m_LocomotionState,
		EPlayerAnimationChannel.SpecialMove => m_SpecialMoveState,
		EPlayerAnimationChannel.Throw => m_ThrowState,
		EPlayerAnimationChannel.Acquisition => m_AcquisitionState,
		EPlayerAnimationChannel.Respawn => m_RespawnState,
		_ => m_StunState
	};

	private bool Request(EPlayerAnimationChannel channel, EPlayerAnimation animation, double? startedAt = null)
	{
		if (!CanControlAnimation || (animation != EPlayerAnimation.None && Definition(animation) == null)) return false;
		if (IsRespawning && channel != EPlayerAnimationChannel.Respawn && channel != EPlayerAnimationChannel.Locomotion && animation != EPlayerAnimation.None) return false;
		PlayerAnimationState previous = State(channel);
		if (previous.m_Animation == animation && (!startedAt.HasValue || previous.m_StartedAt.Equals(startedAt.Value))) return true;
		PlayerAnimationState state = new PlayerAnimationState
		{
			m_Animation = animation,
			m_StartedAt = startedAt ?? AnimationTime,
			m_Version = Math.Max(previous.m_Version, NetworkState(channel).Value.m_Version) + 1
		};
		if (IsSpawned) NetworkState(channel).Value = state;
		else ApplyState(channel, state);
		return true;
	}

	private void ApplyState(EPlayerAnimationChannel channel, PlayerAnimationState state)
	{
		if (channel != EPlayerAnimationChannel.Respawn && state.m_Animation != EPlayerAnimation.None && state.m_StartedAt < m_LastRespawnStartedAt) return;
		m_States[(int)channel] = state;
		if (channel == EPlayerAnimationChannel.Respawn && state.m_Animation == EPlayerAnimation.Respawn)
		{
			m_LastRespawnStartedAt = state.m_StartedAt;
			for (int index = 0; index < m_States.Length; index++)
				if (index != (int)EPlayerAnimationChannel.Respawn) m_States[index] = default;
			m_ServerPullPoseFrame = -1;
		}
		RenderAnimations(false); RefreshRestrictions();
	}

	private void HandleLocomotionChanged(PlayerAnimationState previous, PlayerAnimationState current) => ApplyState(EPlayerAnimationChannel.Locomotion, current);
	private void HandleSpecialMoveChanged(PlayerAnimationState previous, PlayerAnimationState current) => ApplyState(EPlayerAnimationChannel.SpecialMove, current);
	private void HandleThrowChanged(PlayerAnimationState previous, PlayerAnimationState current) => ApplyState(EPlayerAnimationChannel.Throw, current);
	private void HandleAcquisitionChanged(PlayerAnimationState previous, PlayerAnimationState current) => ApplyState(EPlayerAnimationChannel.Acquisition, current);
	private void HandleRespawnChanged(PlayerAnimationState previous, PlayerAnimationState current) => ApplyState(EPlayerAnimationChannel.Respawn, current);
	private void HandleStunChanged(PlayerAnimationState previous, PlayerAnimationState current) => ApplyState(EPlayerAnimationChannel.Stun, current);

	private void Update()
	{
		if (CanControlAnimation)
		{
			bool stunned = m_Stunnable != null && m_Stunnable.IsStunned && !IsRespawning;
			Request(EPlayerAnimationChannel.Stun, stunned ? EPlayerAnimation.Stun : EPlayerAnimation.None);
			UpdateThrowRequirements();
			UpdateAnimationNotifications();
			AdvanceAnimations();
			UpdateLocomotion();
		}
		RefreshRestrictions();
	}

	private void UpdateLocomotion()
	{
		if (IsRespawning) return;
		bool moving = !IsLandingRecovery && m_PlayerController != null && m_SurfaceMover != null &&
			m_PlayerController.IsMatchActionEnabled && m_PlayerController.IsIdle && m_SurfaceMover.CurrentPlaneSpeed > m_MoveSpeedThreshold;
		bool ball = m_BallCarrier != null && m_BallCarrier.HasBall;
		Request(EPlayerAnimationChannel.Locomotion, moving ? (ball ? EPlayerAnimation.RunBall : EPlayerAnimation.Run) : (ball ? EPlayerAnimation.IdleBall : EPlayerAnimation.Idle));
	}

	private void AdvanceAnimations()
	{
		bool hasBall = HasAnimationBall;
		for (int index = 0; index < m_States.Length; index++)
		{
			EPlayerAnimationChannel channel = (EPlayerAnimationChannel)index;
			for (int step = 0; step < 8; step++)
			{
				PlayerAnimationState state = State(channel);
				PlayerAnimationDefinition definition = Definition(state.m_Animation);
				if (!state.IsComplete(definition, AnimationTime, hasBall) || definition.Completion == EPlayerAnimationCompletion.Hold) break;
				NotifyAnimationProgress(channel, state);
				if (!State(channel).Equals(state)) break;
				EPlayerAnimation next = definition.Completion == EPlayerAnimationCompletion.Next ? definition.NextAnimation : EPlayerAnimation.None;
				if (m_UltraChargeFull && PlayerAnimationCatalog.GetAcquisitionPhase(state.m_Animation) == EBallAcquisitionPhase.Set)
					next = PlayerAnimationCatalog.GetAcquisitionAnimation(EBallAcquisitionPhase.Lock, PlayerAnimationCatalog.IsAirAcquisition(state.m_Animation));
				if (!Request(channel, next, state.m_StartedAt + definition.GetDuration(hasBall))) break;
			}
		}
	}

	private void LateUpdate()
	{
		UpdateAimBlend();
		RenderAnimations(false);
		SampleFootsteps();
		UpdateLandingRecovery();
		RefreshRestrictions();
	}

	private Animator GetActivePlayerAnimator()
	{
		if (m_Animators == null) return null;
		foreach (Animator animator in m_Animators)
		{
			if (animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null)
			{
				return animator;
			}
		}
		return null;
	}

	private PlayerAnimationState LocomotionPose()
	{
		PlayerAnimationState state = State(EPlayerAnimationChannel.Locomotion);
		if (state.m_Animation == EPlayerAnimation.None) state.m_Animation = EPlayerAnimation.Idle;
		return state;
	}

	private void ResolveLayerStates(
		double now,
		bool hasBall,
		out PlayerAnimationState baseState,
		out PlayerAnimationState throwState,
		out PlayerAnimationState acquisitionState,
		out PlayerAnimationState stunState)
	{
		baseState = State(EPlayerAnimationChannel.SpecialMove).Resolve(m_AnimationCatalog, now, hasBall);
		if (baseState.m_Animation == EPlayerAnimation.None) baseState = LocomotionPose();
		if (IsRespawning) baseState = State(EPlayerAnimationChannel.Respawn);
		throwState = IsRespawning ? default : State(EPlayerAnimationChannel.Throw).Resolve(m_AnimationCatalog, now);
		acquisitionState = AcquisitionPose(now);
		stunState = IsRespawning ? default : State(EPlayerAnimationChannel.Stun);
	}

	/// <summary>
	/// リプレイ記録用に、現在の描画基準アニメーション状態一式を取得します。
	/// </summary>
	public ReplayPlayerAnimationSnapshot CaptureReplayAnimationSnapshot()
	{
		double now = AnimationTime;
		bool hasBall = HasAnimationBall;
		ResolveLayerStates(
			now,
			hasBall,
			out PlayerAnimationState baseState,
			out PlayerAnimationState throwState,
			out PlayerAnimationState acquisitionState,
			out PlayerAnimationState stunState);

		return new ReplayPlayerAnimationSnapshot
		{
			m_IsValid = m_AnimationCatalog != null,
			m_SampleTime = now,
			m_HasBall = hasBall,
			m_AimBlendInput = m_RenderedAimInput,
			m_BaseState = baseState,
			m_ThrowState = throwState,
			m_AcquisitionState = acquisitionState,
			m_StunState = stunState
		};
	}

	private void RenderAnimations(bool force)
	{
		if (m_Playback == null || m_AnimationCatalog == null) return;
		double now = AnimationTime;
		bool hasBall = HasAnimationBall;
		ResolveLayerStates(
			now,
			hasBall,
			out PlayerAnimationState baseState,
			out PlayerAnimationState throwState,
			out PlayerAnimationState acquisition,
			out PlayerAnimationState stun);
		foreach (PlayerAnimationPlayback target in m_Playback)
		{
			if (!target.IsActive) { target.Evaluate(false); continue; }
			Animator actor = target.Animator;
			bool changed = target.SetAimBlendInput(m_RenderedAimInput);
			changed |= target.Render(0, baseState, m_AnimationCatalog, now, force, hasBall);
			changed |= target.Render(actor.GetLayerIndex("Throw Layer"), throwState, m_AnimationCatalog, now, force, hasBall);
			changed |= target.Render(actor.GetLayerIndex("Catch Layer"), acquisition, m_AnimationCatalog, now, force, hasBall);
			changed |= target.Render(actor.GetLayerIndex("Stun Layer"), stun, m_AnimationCatalog, now, force, hasBall);
			target.Evaluate(changed);
		}
	}

	private void SampleChannel(EPlayerAnimationChannel channel, PlayerAnimationState state, double now)
	{
		if (m_Playback == null) return;
		string layerName = channel switch
		{
			EPlayerAnimationChannel.Throw => "Throw Layer",
			EPlayerAnimationChannel.Acquisition => "Catch Layer",
			EPlayerAnimationChannel.Stun => "Stun Layer",
			_ => "Base Layer"
		};
		bool hasBall = HasAnimationBall;
		state = state.Resolve(m_AnimationCatalog, now, hasBall);
		foreach (PlayerAnimationPlayback target in m_Playback)
		{
			if (!target.IsActive) continue;
			target.Evaluate(target.Render(target.Animator.GetLayerIndex(layerName), state, m_AnimationCatalog, now, true, hasBall));
		}
	}

	private void RefreshRestrictions()
	{
		bool respawn = IsRespawning, landing = IsLandingRecovery;
		if (landing != m_LandingRecoveryWasActive)
		{
			m_LandingRecoveryWasActive = landing;
			m_LandingContact?.ResetContact();
			LandingRecoveryChanged?.Invoke();
		}
		if (respawn != m_RespawnWasActive)
		{
			m_RespawnWasActive = respawn;
			RespawnAnimationChanged?.Invoke();
		}
	}
}
