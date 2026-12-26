using SoundSystem;
using Unity.Netcode;
using UnityEngine;

public partial class PlayerController
{
	private SoundHandle m_HoldAudio;
	private double m_MoveSoundHoldStarted;
	private readonly NetworkVariable<byte> m_SharedCharge = new NetworkVariable<byte>(
		0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private PlayerNetworkProfile m_AudioProfile;
	private bool m_HoldAudible;
	private ETeamType AudioTeam => m_AudioProfile != null ? m_AudioProfile.Team : ETeamType.None;
	private GameObject m_AudioLockTarget;

	private bool IsTutorialAudioIsolated =>
		MatchManager.Instance != null && MatchManager.Instance.IsTutorialIsolationActive &&
		!MatchManager.Instance.IsTutorialFreePractice(OwnerClientId);

	/// <summary>長押し音は操作した端末で開始・解除し、対象が確定した瞬間にロック音を鳴らします。</summary>
	private void UpdateActionAudio()
	{
		bool charging = !IsStunned && (m_IsChargingElectric || m_HasStartedPassCharge || m_IsMoveActionHeld);
		var audience = GameSoundBank.Audience(EGameSound.ActionHold);
		// 特殊移動の操作自体は変えず、音の開始だけを遅らせます。
		bool moveHold = m_IsMoveActionHeld && Time.unscaledTimeAsDouble - m_MoveSoundHoldStarted >= GameSoundBank.SpecialMoveHoldSeconds;
		bool holdSound = !IsStunned && (m_IsChargingElectric || m_HasStartedPassCharge || moveHold);
		bool isolated = IsTutorialAudioIsolated;
		byte share = !isolated && holdSound && (audience & ~ESoundAudience.Self) != 0 ? (byte)audience : (byte)0;
		if (IsSpawned && m_SharedCharge.Value != share) m_SharedCharge.Value = share;
		UpdateHoldPlayback(holdSound, audience);
		if (!charging)
		{
			m_AudioLockTarget = null;
			return;
		}
		var target = m_LockOnProvider != null && m_LockOnProvider.HasValidTarget ? m_LockOnProvider.CurrentTargetObject : null;
		if (target != null && m_IsChargingElectric &&
			(m_BallCarrier == null || m_BallCarrier.HasBall || m_ElectricAction == null || !m_ElectricAction.CanAcquireLockedBall(AudioTeam)))
		{
			target = null;
		}
		// 追尾パスは実際に発射できる条件を満たしてから完了音を鳴らします。
		if (target != null && m_HasStartedPassCharge &&
			(m_BallCarrier == null || !m_BallCarrier.HasBall || !m_BallCarrier.IsPassChargeFull ||
				m_LockOnProvider.CurrentTargetType != ELockOnTargetType.AllyPlayer))
		{
			target = null;
		}
		if (target != null && target != m_AudioLockTarget) EmitMovementSound(EGameSound.LockComplete);
		m_AudioLockTarget = target;
	}

	private void StopActionAudio()
	{
		if (IsSpawned && IsOwner && m_SharedCharge.Value != 0) m_SharedCharge.Value = 0;
		UpdateHoldPlayback(false);
		m_AudioLockTarget = null;
	}

	private void UpdateHoldPlayback(bool charging, ESoundAudience audience = ESoundAudience.Self)
	{
		bool audible = charging && !ReplayPlayer.IsReplayActive && GameSoundAudience.CanHear(audience, OwnerClientId, AudioTeam);
		if (audible == m_HoldAudible) return;
		m_HoldAudible = audible;
		if (audible)
		{
			m_HoldAudio = GameSoundBank.Play(EGameSound.ActionHold, transform);
		}
		else
		{
			if (m_HoldAudio.IsValid)
			{
				SoundManager.Instance?.Stop(m_HoldAudio);
			}
			m_HoldAudio = default;
		}
	}

	internal void EmitMovementSound(EGameSound cue, Vector3? point = null, bool localOnly = false)
	{
		if (!IsSpawned || !IsOwner || ReplayPlayer.IsReplayActive) return;
		Vector3 position = point ?? transform.position;
		var audience = GameSoundBank.Audience(cue);
		if (audience == ESoundAudience.None) return;
		if (localOnly || IsTutorialAudioIsolated)
		{
			if ((audience & ESoundAudience.Self) != 0) GameSoundBank.Play(cue, transform, position);
			return;
		}
		if (audience == ESoundAudience.Self)
		{
			GameSoundBank.Play(cue, transform, position);
			return;
		}
		MovementSoundRpc(cue, position, AudioTeam, audience);
	}

	// 自端末の決定音はUI側で再生し、ここでは他端末への通知だけを行います。
	internal void EmitSharedMenuClick(ESoundAudience audience)
	{
		if (!IsSpawned || !IsOwner || ReplayPlayer.IsReplayActive) return;

		if (IsTutorialAudioIsolated) return;
		var others = audience & ~ESoundAudience.Self;
		if (others != ESoundAudience.None) MovementSoundRpc(EGameSound.MenuClick, transform.position, AudioTeam, others);
	}

	/// <summary>通知に入れた発生時の座標を使い、対象に含まれる端末で一度だけ再生します。</summary>
	[Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Owner, Delivery = RpcDelivery.Unreliable)]
	private void MovementSoundRpc(EGameSound cue, Vector3 point, ETeamType team, ESoundAudience audience)
	{
		if (!ReplayPlayer.IsReplayActive && GameSoundAudience.CanHear(audience, OwnerClientId, team))
			GameSoundBank.Play(cue, transform, point);
	}
}
