using System;
using System.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// スタンの適用時刻と残り時間を管理し、空中では移動を保って着地後へ残り時間を引き継ぎます。
/// </summary>
public partial class PlayerController : IStunnable
{
	private Coroutine m_StunCoroutine;
	private bool m_IsStunned;
	private bool m_IsStunnedOnFlying;
	private double m_PendingStunExpiresAt;
	private bool HasPendingAirStun => m_IsStunnedOnFlying && m_PendingStunExpiresAt > Time.timeAsDouble;

	/// <summary>
	/// サーバー側から発生時刻付きでスタンを適用します(IStunnable)。
	/// </summary>
	public void ApplyTimedStunServer(float duration, double serverAppliedAt)
	{
		if (!IsServer || !IsSpawned)
		{
			return;
		}

		ApplyTimedStunOwnerRpc(duration, serverAppliedAt);
	}

	/// <summary>
	/// HostからOwnerへ通常のスタン適用を要求します。
	/// </summary>
	[Rpc(SendTo.Owner)]
	public void ApplyStunOwnerRpc(float duration) => ApplyStunWithSound(duration);

	/// <summary>
	/// サーバーの発生時刻から通信中の経過時間を差し引いてスタンを適用します。
	/// </summary>
	[Rpc(SendTo.Owner)]
	public void ApplyTimedStunOwnerRpc(float duration, double serverAppliedAt)
	{
		double elapsed = Math.Max(0d, NetworkManager.ServerTime.Time - serverAppliedAt);
		ApplyStunWithSound(Mathf.Max(0f, duration - (float)elapsed));
	}

	private void ApplyStunWithSound(float duration)
	{
		if (duration <= 0f) return;
		EmitMovementSound(EGameSound.Stunned);
		ApplyStun(duration);
	}

	private void ClearPendingStun()
	{
		m_IsStunnedOnFlying = false;
		m_PendingStunExpiresAt = 0d;
	}

	private void UpdatePendingStun()
	{
		if (!m_IsStunnedOnFlying) return;
		float remaining = Mathf.Max(0f, (float)(m_PendingStunExpiresAt - Time.timeAsDouble));
		if (remaining <= 0f) { ClearPendingStun(); return; }
		if (IsFalling || m_IsFlightActive || IsStunned) return;
		ClearPendingStun();
		m_StunCoroutine = StartCoroutine(StunRoutine(remaining));
	}

	/// <summary>
	/// 地上では即座に開始し、空中では現在時刻から終了期限を記録します。
	/// </summary>
	public void ApplyStun(float duration)
	{
		if (duration <= 0f) return;
		if (m_StunCoroutine != null) { StopCoroutine(m_StunCoroutine); m_StunCoroutine = null; }
		m_IsStunned = false;
		ClearPendingStun();
		if (IsFalling || m_IsFlightActive)
		{
			if (m_HasPendingAirMove) CancelPendingMoveAction();
			m_IsStunnedOnFlying = true;
			m_PendingStunExpiresAt = Time.timeAsDouble + duration;
		}
		else m_StunCoroutine = StartCoroutine(StunRoutine(duration));
	}

	private IEnumerator StunRoutine(float duration)
	{
		CancelAllActiveActionsAndEffects();
		m_IsStunned = true;
		m_AimGuide?.SetConstantReticleActive(false);
		m_GravityMover?.StopFalling();
		yield return new WaitForSeconds(duration);
		m_IsStunned = false;
		m_StunCoroutine = null;
		if (CanPerformActions) m_AimGuide?.SetConstantReticleActive(true);
	}
}
