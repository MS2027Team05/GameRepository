/// <summary>
/// 取得・引き寄せのゲーム側段階を共通の再生状態へ変換します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	public EBallAcquisitionPhase AcquisitionPhase
	{
		get
		{
			EPlayerAnimation animation = Current(EPlayerAnimationChannel.Acquisition);
			if (animation == EPlayerAnimation.UltraAim) return EBallAcquisitionPhase.Aim;
			return animation >= EPlayerAnimation.LiftUp && animation <= EPlayerAnimation.UltraContain
				? (EBallAcquisitionPhase)((int)animation - (int)EPlayerAnimation.LiftUp + 1) : EBallAcquisitionPhase.None;
		}
	}
	public bool IsAcquisitionActive => AcquisitionPhase != EBallAcquisitionPhase.None;
	public bool IsAcquisitionAiming => AcquisitionPhase == EBallAcquisitionPhase.Set || AcquisitionPhase == EBallAcquisitionPhase.Charge ||
		AcquisitionPhase == EBallAcquisitionPhase.Lock || AcquisitionPhase == EBallAcquisitionPhase.Aim;
	public bool IsAcquisitionBusy => AcquisitionPhase == EBallAcquisitionPhase.LiftUp || AcquisitionPhase == EBallAcquisitionPhase.Catch ||
		AcquisitionPhase == EBallAcquisitionPhase.Shot || AcquisitionPhase == EBallAcquisitionPhase.Running || AcquisitionPhase == EBallAcquisitionPhase.Contain;
	public bool BeginUltraSet()
	{
		m_UltraChargeFull = false;
		return PlayAcquisitionStage(EBallAcquisitionPhase.Set, AnimationTime);
	}
	public bool BeginUltraShot() => PlayAcquisitionStage(EBallAcquisitionPhase.Shot, AnimationTime);
	public void SetUltraChargeFull(bool full)
	{
		m_UltraChargeFull = full;
		if (full && AcquisitionPhase == EBallAcquisitionPhase.Charge)
			PlayAcquisitionStage(EBallAcquisitionPhase.Lock, AnimationTime);
	}
	public void CancelAcquisitionCharge()
	{
		if (IsAcquisitionAiming) CancelAcquisitionAnimation();
	}
	public void EndUltraShotWithoutPull()
	{
		if (AcquisitionPhase == EBallAcquisitionPhase.Shot) CancelAcquisitionAnimation();
	}
	public void CancelAcquisitionAnimation() => Request(EPlayerAnimationChannel.Acquisition, EPlayerAnimation.None);
	public bool PlayAcquisitionStage(EBallAcquisitionPhase phase, double startedAt)
	{
		if (phase != EBallAcquisitionPhase.None && (IsRespawning || IsStunPlaying ||
			m_AcquisitionSettings == null || !m_AcquisitionSettings.IsConfigured ||
			m_PlayerController != null && (!m_PlayerController.CanPerformActions || m_PlayerController.IsStunned))) return false;
		return Request(EPlayerAnimationChannel.Acquisition, PlayerAnimationCatalog.GetAcquisitionAnimation(phase), startedAt);
	}
	public void SampleAcquisitionPose(EBallAcquisitionPhase phase, double startedAt)
	{
		if (IsRespawning) return;
		PlayerAnimationState state = new PlayerAnimationState
		{
			m_Animation = PlayerAnimationCatalog.GetAcquisitionAnimation(phase),
			m_StartedAt = startedAt,
			m_Version = State(EPlayerAnimationChannel.Acquisition).m_Version
		};
		SampleChannel(EPlayerAnimationChannel.Acquisition, state, AnimationTime);
	}
	public void SampleServerPullPose(EBallAcquisitionPhase phase, double startedAt)
	{
		if (IsRespawning) return;
		m_ServerPullPoseFrame = UnityEngine.Time.frameCount;
		m_ServerPullPose = new PlayerAnimationState
		{
			m_Animation = PlayerAnimationCatalog.GetAcquisitionAnimation(phase),
			m_StartedAt = startedAt,
			m_Version = State(EPlayerAnimationChannel.Acquisition).m_Version
		};
		SampleChannel(EPlayerAnimationChannel.Acquisition, m_ServerPullPose, AnimationTime);
	}
}
