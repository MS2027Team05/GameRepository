using SoundSystem;
using Unity.Netcode;
using UnityEngine;

public partial class PlayerController
{
	private SoundHandle m_HoldAudio;
	private bool m_WasChargingAudio;
	private GameObject m_AudioLockTarget;

	/// <summary>長押し音は操作した端末で開始・解除し、対象が確定した瞬間にロック音を鳴らします。</summary>
	private void UpdateActionAudio()
	{
		bool charging = !IsStunned && (m_IsChargingElectric || m_HasStartedPassCharge || m_IsMoveActionHeld);
		if (!charging)
		{
			StopActionAudio();
			return;
		}
		if (!m_WasChargingAudio)
		{
			m_WasChargingAudio = true;
			m_HoldAudio = GameSoundBank.Play(EGameSound.ActionHold, transform);
		}
		var target = m_LockOnProvider != null && m_LockOnProvider.HasValidTarget ? m_LockOnProvider.CurrentTargetObject : null;
		if (target != null && target != m_AudioLockTarget) GameSoundBank.Play(EGameSound.LockComplete, transform);
		m_AudioLockTarget = target;
	}

	private void StopActionAudio()
	{
		if (m_HoldAudio.IsValid) SoundManager.Instance?.Stop(m_HoldAudio);
		m_HoldAudio = default;
		m_WasChargingAudio = false;
		m_AudioLockTarget = null;
	}

	internal void EmitMovementSound(EGameSound cue)
	{
		if (IsSpawned && IsOwner) MovementSoundRpc(cue);
	}

	/// <summary>所有端末で確定した動作を、各クライアントでそのプレイヤーの位置から一度再生します。</summary>
	[Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Owner)]
	private void MovementSoundRpc(EGameSound cue)
	{
		if (!ReplayPlayer.IsReplayActive) GameSoundBank.Play(cue, transform);
	}
}
