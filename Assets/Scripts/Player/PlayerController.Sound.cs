using SoundSystem;
using Unity.Netcode;
using UnityEngine;

public partial class PlayerController
{
	private SoundHandle m_HoldAudio;
	private readonly NetworkVariable<byte> m_SharedCharge = new NetworkVariable<byte>(
		0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
	private PlayerNetworkProfile m_AudioProfile;
	private bool m_HoldAudible;
	private ETeamType AudioTeam => m_AudioProfile != null ? m_AudioProfile.Team : ETeamType.None;
	private GameObject m_AudioLockTarget;

	/// <summary>長押し音は操作した端末で開始・解除し、対象が確定した瞬間にロック音を鳴らします。</summary>
	private void UpdateActionAudio()
	{
		bool charging = !IsStunned && (m_IsChargingElectric || m_HasStartedPassCharge || m_IsMoveActionHeld);
		var audience = GameSoundBank.Audience(EGameSound.ActionHold);
		// 0は解除。共有中は再生対象を一緒に同期し、途中参加者にも同じ条件を渡します。
		byte share = charging && audience != ESoundAudience.LocalOnly ? (byte)(1 + (int)audience) : (byte)0;
		if (IsSpawned && m_SharedCharge.Value != share) m_SharedCharge.Value = share;
		UpdateHoldPlayback(charging, audience);
		if (!charging)
		{
			m_AudioLockTarget = null;
			return;
		}
		var target = m_LockOnProvider != null && m_LockOnProvider.HasValidTarget ? m_LockOnProvider.CurrentTargetObject : null;
		if (target != null && target != m_AudioLockTarget) EmitMovementSound(EGameSound.LockComplete);
		m_AudioLockTarget = target;
	}

	private void StopActionAudio()
	{
		if (IsSpawned && IsOwner && m_SharedCharge.Value != 0) m_SharedCharge.Value = 0;
		UpdateHoldPlayback(false);
		m_AudioLockTarget = null;
	}

	private void UpdateHoldPlayback(bool charging, ESoundAudience audience = ESoundAudience.LocalOnly)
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
			if (m_HoldAudio.IsValid) SoundManager.Instance?.Stop(m_HoldAudio);
			m_HoldAudio = default;
		}
	}

	internal void EmitMovementSound(EGameSound cue, Vector3? point = null)
	{
		if (!IsSpawned || !IsOwner || ReplayPlayer.IsReplayActive) return;
		Vector3 position = point ?? transform.position;
		var audience = GameSoundBank.Audience(cue);
		if (audience == ESoundAudience.LocalOnly)
		{
			GameSoundBank.Play(cue, transform, position);
			return;
		}
		MovementSoundRpc(cue, position, AudioTeam, audience);
	}

	/// <summary>通知に入れた発生時の座標を使い、対象に含まれる端末で一度だけ再生します。</summary>
	[Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Owner)]
	private void MovementSoundRpc(EGameSound cue, Vector3 point, ETeamType team, ESoundAudience audience)
	{
		if (!ReplayPlayer.IsReplayActive && GameSoundAudience.CanHear(audience, OwnerClientId, team))
			GameSoundBank.Play(cue, transform, point);
	}
}
