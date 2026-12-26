/// <summary>
/// 取得・引き寄せのゲーム側段階を共通の再生状態へ変換します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	public EBallAcquisitionPhase AcquisitionPhase => PlayerAnimationCatalog.GetAcquisitionPhase(Current(EPlayerAnimationChannel.Acquisition));
	public bool IsAirAcquisition => PlayerAnimationCatalog.IsAirAcquisition(Current(EPlayerAnimationChannel.Acquisition));
	public bool IsAcquisitionActive => AcquisitionPhase != EBallAcquisitionPhase.None;
	public bool IsAcquisitionAiming => AcquisitionPhase == EBallAcquisitionPhase.Set || AcquisitionPhase == EBallAcquisitionPhase.Charge ||
		AcquisitionPhase == EBallAcquisitionPhase.Lock || AcquisitionPhase == EBallAcquisitionPhase.Aim;
	public bool IsAcquisitionBusy => AcquisitionPhase == EBallAcquisitionPhase.LiftUp || AcquisitionPhase == EBallAcquisitionPhase.Catch ||
		AcquisitionPhase == EBallAcquisitionPhase.Shot || AcquisitionPhase == EBallAcquisitionPhase.Running || AcquisitionPhase == EBallAcquisitionPhase.Contain;

	private PlayerAnimationState AcquisitionPose(double now)
	{
		if (IsRespawning) return default;
		PlayerAnimationState pose = IsServer && m_ServerPullPoseFrame == UnityEngine.Time.frameCount
			? m_ServerPullPose : State(EPlayerAnimationChannel.Acquisition);
		return pose.Resolve(m_AnimationCatalog, now);
	}
	public bool BeginUltraSet()
	{
		m_UltraChargeFull = false;
		bool airborne = m_PlayerController != null && m_PlayerController.IsFalling &&
			m_AcquisitionSettings != null && m_AcquisitionSettings.SupportsAirUltra;
		return PlayAcquisitionStage(EBallAcquisitionPhase.Set, AnimationTime, airborne);
	}
	public bool BeginUltraShot() => PlayAcquisitionStage(EBallAcquisitionPhase.Shot, AnimationTime, IsAirAcquisition);
	public void SetUltraChargeFull(bool full)
	{
		m_UltraChargeFull = full;
		if (full && AcquisitionPhase == EBallAcquisitionPhase.Charge)
			PlayAcquisitionStage(EBallAcquisitionPhase.Lock, AnimationTime, IsAirAcquisition);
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
	public bool PlayAcquisitionStage(EBallAcquisitionPhase phase, double startedAt, bool airborne = false)
	{
		if (phase != EBallAcquisitionPhase.None)
		{
			// 発射・引き寄せ進行中の段階は着地受け身中でも継続させ、新規チャージ開始のみ行動許可を要求する
			bool isInProgressPhase = phase == EBallAcquisitionPhase.LiftUp ||
				phase == EBallAcquisitionPhase.Catch ||
				(byte)phase >= (byte)EBallAcquisitionPhase.Shot;
			bool isStunned = m_Stunnable != null && m_Stunnable.IsStunned;
			bool canPerform = m_PlayerController == null
				? !isStunned
				: (isInProgressPhase
					? (m_PlayerController.IsMatchActionEnabled && !isStunned)
					: (m_PlayerController.CanPerformActions && !isStunned));
			if (IsRespawning || IsStunPlaying ||
				m_AcquisitionSettings == null || !m_AcquisitionSettings.IsConfigured ||
				!canPerform)
			{
				return false;
			}
		}

		return Request(EPlayerAnimationChannel.Acquisition, PlayerAnimationCatalog.GetAcquisitionAnimation(phase, airborne), startedAt);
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
	public void SampleServerPullPose(EBallAcquisitionPhase phase, double startedAt, bool airborne)
	{
		if (IsRespawning) return;
		m_ServerPullPoseFrame = UnityEngine.Time.frameCount;
		m_ServerPullPose = new PlayerAnimationState
		{
			m_Animation = PlayerAnimationCatalog.GetAcquisitionAnimation(phase, airborne),
			m_StartedAt = startedAt,
			m_Version = State(EPlayerAnimationChannel.Acquisition).m_Version
		};
		SampleChannel(EPlayerAnimationChannel.Acquisition, m_ServerPullPose, AnimationTime);
	}
}
