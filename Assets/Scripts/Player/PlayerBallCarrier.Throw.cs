using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Clientの通常投球をHostで予約します。手離れまでの時間を射出要求の通信に使い、
/// 所持解除と物理演算は従来どおりHostのBallControllerに任せます。
/// </summary>
public partial class PlayerBallCarrier
{
	private struct ScheduledThrow
	{
		public BallController m_Ball;
		public double m_ReleaseAt;
		public Vector3 m_Direction;
		public bool m_UseTargetPoint;
		public Vector3 m_TargetPoint;
	}

	private ScheduledThrow m_ScheduledThrow;

	/// <summary>
	/// 投球モーションの開始と同時に照準を送ります。
	/// Host本人は通信待ちがないため、従来の手離れ通知で射出します。
	/// </summary>
	internal bool TryScheduleThrow(Vector3 direction, bool useTargetPoint, Vector3 targetPoint)
	{
		if (!IsSpawned || IsServer || !IsOwner || !HasBall || ThrowNotifyDelay <= 0f) return false;

		// 描画用のServerTimeには補間用の遅れがあります。入力時点のHost時刻を推定して渡します。
		double startedAt = NetworkManager.LocalTime.Time - NetworkManager.NetworkTimeSystem.LocalBufferSec;
		if (startedAt < 0d) return false;
		RequestShootServerRpc(direction, useTargetPoint, targetPoint, startedAt);
		return true;
	}

	private float ThrowNotifyDelay => m_AcquisitionAnimation != null && m_AcquisitionAnimation.AnimationCatalog != null
		? m_AcquisitionAnimation.AnimationCatalog.Get(EPlayerAnimation.ThrowPlay)?.NotifyDelay ?? 0f : 0f;

	internal void SuppressPickupAfterThrow()
	{
		m_LocalPickupSuppressUntil = Time.time + m_LocalPickupSuppressDuration;
	}

	internal void CancelScheduledThrow()
	{
		if (IsSpawned && IsOwner && !IsServer && HasBall) CancelScheduledThrowServerRpc();
	}

	[ServerRpc]
	private void CancelScheduledThrowServerRpc()
	{
		m_ScheduledThrow = default;
	}

	/// <summary>
	/// 手離れまでの長さはHostのカタログから取得します。
	/// 端末間の時計のずれで、モーション開始から手離れまでの時間を超えて待たないようにします。
	/// </summary>
	private void ScheduleThrowServer(BallController ball, Vector3 direction, bool useTargetPoint, Vector3 targetPoint, double startedAt)
	{
		if (m_ScheduledThrow.m_Ball != null || ball.CurrentHolder != this || double.IsInfinity(startedAt)) return;
		double now = NetworkManager.ServerTime.Time;
		m_ScheduledThrow = new ScheduledThrow
		{
			m_Ball = ball,
			m_ReleaseAt = System.Math.Min(startedAt, now) + ThrowNotifyDelay,
			m_Direction = direction,
			m_UseTargetPoint = useTargetPoint,
			m_TargetPoint = targetPoint
		};
	}

	/// <summary>
	/// アニメーションが手の位置を更新した後に、指定時刻を過ぎた予約を一度だけ実行します。
	/// 通信中に手離れ時刻を過ぎた場合も、受信後にもう一度モーションの長さを待ちません。
	/// </summary>
	private void LateUpdate()
	{
		BallController ball = m_ScheduledThrow.m_Ball;
		if (ball == null || !IsSpawned || !IsServer || NetworkManager.ServerTime.Time < m_ScheduledThrow.m_ReleaseAt) return;

		ScheduledThrow request = m_ScheduledThrow;
		m_ScheduledThrow = default;
		if (!ball.IsSpawned || ball.CurrentHolder != this || !HasBall || ball.IsStealing || ball.IsMatchPaused) return;
		if (m_PlayerController != null && (!m_PlayerController.CanPerformActions || m_PlayerController.IsStunned)) return;
		if (m_AcquisitionAnimation != null && (m_AcquisitionAnimation.IsStunPlaying || m_AcquisitionAnimation.IsRespawning)) return;

		ShootServer(ball, request.m_Direction, request.m_UseTargetPoint, request.m_TargetPoint);
	}
}
