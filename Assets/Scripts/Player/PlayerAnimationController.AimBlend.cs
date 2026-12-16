using Unity.Netcode;
using UnityEngine;

public sealed partial class PlayerAnimationController
{
	// 通信は最大20回/秒とし、キー解放や動作終了によるゼロ入力は即時通知します。
	private const double m_AimInputSendInterval = 0.05d;
	private const float m_AimInputChangeThresholdSq = 0.0001f;
	private readonly NetworkVariable<Vector2> m_AimMoveInput = new NetworkVariable<Vector2>(default,
		NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private PlayerInputReceiver m_AimInputReceiver;
	private Vector2 m_RenderedAimInput;
	private Vector2 m_AimInputVelocity;
	private double m_LastAimInputSentAt = double.NegativeInfinity;

	private void ResetAimBlend()
	{
		m_RenderedAimInput = Vector2.zero;
		m_AimInputVelocity = Vector2.zero;
		m_LastAimInputSentAt = double.NegativeInfinity;
	}

	private void UpdateAimBlend()
	{
		bool hasBall = HasAnimationBall;
		PlayerAimBlendSettings settings = m_AnimationCatalog != null ? m_AnimationCatalog.GetAimBlendSettings(false, hasBall) : null;
		double now = AnimationTime;
		PlayerAnimationState specialMove = State(EPlayerAnimationChannel.SpecialMove).Resolve(m_AnimationCatalog, now, hasBall);
		PlayerAnimationDefinition acquisition = m_AnimationCatalog?.Get(AcquisitionPose(now).m_Animation);
		bool specialMoveBlend = settings != null && settings.IsConfigured && !IsAcquisitionBusy &&
			specialMove.m_Animation == EPlayerAnimation.SpecialMoveStandby;
		bool acquisitionBlend = acquisition != null && acquisition.TryGetAcquisitionBlend(false, out _, out _);
		bool active = !IsRespawning && !IsStunPlaying && (specialMoveBlend || acquisitionBlend);
		Vector2 input = Vector2.zero;
		if (active)
		{
			input = CanControlAnimation
				? (m_AimInputReceiver != null ? Vector2.ClampMagnitude(m_AimInputReceiver.MoveInput, 1f) : Vector2.zero)
				: m_AimMoveInput.Value;
		}

		if (CanControlAnimation && IsSpawned)
		{
			float differenceSq = (input - m_AimMoveInput.Value).sqrMagnitude;
			bool reset = input == Vector2.zero && m_AimMoveInput.Value != Vector2.zero;
			if (reset || (differenceSq > m_AimInputChangeThresholdSq &&
				AnimationTime - m_LastAimInputSentAt >= m_AimInputSendInterval))
			{
				m_AimMoveInput.Value = input;
				m_LastAimInputSentAt = AnimationTime;
			}
		}

		if (!active)
		{
			m_RenderedAimInput = Vector2.zero;
			m_AimInputVelocity = Vector2.zero;
			return;
		}
		float blendDuration = settings != null ? settings.InputBlendDuration : 0f;
		if (blendDuration <= 0f)
		{
			m_RenderedAimInput = input;
			m_AimInputVelocity = Vector2.zero;
			return;
		}
		m_RenderedAimInput = Vector2.SmoothDamp(m_RenderedAimInput, input, ref m_AimInputVelocity,
			blendDuration, Mathf.Infinity, Time.deltaTime);
		m_RenderedAimInput = Vector2.ClampMagnitude(m_RenderedAimInput, 1f);
	}
}
