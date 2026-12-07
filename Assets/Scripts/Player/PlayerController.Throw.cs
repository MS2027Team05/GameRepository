using UnityEngine;

/// <summary>
/// ボタン解放時の照準を保持し、投球モーションの手離れ通知で発射を要求します。
/// </summary>
public partial class PlayerController
{
	private struct PendingBallThrow
	{
		public Vector3 m_Direction;
		public Vector3 m_TargetPoint;
		public bool m_UseTargetPoint;
		public GameObject m_HomingTarget;
	}

	private PendingBallThrow m_PendingBallThrow;
	private bool m_HasPendingBallThrow;
	private Quaternion? m_ThrowFacingRotation;

	private void InitializeBallThrow()
	{
		if (m_AnimationController != null) m_AnimationController.ThrowReleaseReached += HandleThrowReleaseReached;
	}

	private void QueueBallThrow(GameObject homingTarget)
	{
		if (m_HasPendingBallThrow || m_BallCarrier == null || !m_BallCarrier.HasBall) return;
		Quaternion aimRotation = GetAimRotation();
		Vector3 direction = aimRotation * Vector3.forward;
		PendingBallThrow request = new PendingBallThrow
		{
			m_Direction = direction,
			m_HomingTarget = homingTarget
		};
		if (m_AimGuide != null && m_AimGuide.TryGetShotAim(direction, out Vector3 point, out Vector3 aimDirection))
		{
			request.m_UseTargetPoint = true;
			request.m_TargetPoint = point;
			request.m_Direction = aimDirection;
		}
		m_PendingBallThrow = request;
		m_HasPendingBallThrow = true;
		m_ThrowFacingRotation = aimRotation;
		if (m_AnimationController == null || !m_AnimationController.BeginThrowPlay())
		{
			CancelPendingBallThrow();
			Debug.LogWarning("投球アニメーションのクリップ・手離れ位置・専用レイヤーを確認してください。", this);
		}
	}

	private void UpdatePendingBallThrow()
	{
		if (m_HasPendingBallThrow && !CanReleasePendingBallThrow()) CancelPendingBallThrow();
		if (!m_HasPendingBallThrow && (m_AnimationController == null || !m_AnimationController.IsThrowPlaying))
		{
			m_ThrowFacingRotation = null;
		}
	}

	private bool CanReleasePendingBallThrow()
	{
		return (!IsSpawned || IsOwner) && m_IsMatchActionEnabled && !IsStunned &&
			m_BallCarrier != null && m_BallCarrier.HasBall;
	}

	private void HandleThrowReleaseReached()
	{
		if (!m_HasPendingBallThrow) return;
		if (!CanReleasePendingBallThrow())
		{
			CancelPendingBallThrow();
			return;
		}
		PendingBallThrow request = m_PendingBallThrow;
		// 発射による所持状態変更の通知より先に予約を解除し、重複発射を防ぎます。
		m_HasPendingBallThrow = false;
		m_PendingBallThrow = default;
		if (request.m_HomingTarget != null)
		{
			m_BallCarrier.ShootHoming(request.m_HomingTarget, ELockOnTargetType.AllyPlayer);
		}
		else if (request.m_UseTargetPoint)
		{
			// 発射待ち中に追尾対象が消えた場合も、解放時の照準へ通常投げできます。
			m_BallCarrier.ShootAt(request.m_TargetPoint, request.m_Direction);
		}
		else
		{
			m_BallCarrier.Shoot(request.m_Direction);
		}
	}

	private void CancelPendingBallThrow()
	{
		m_HasPendingBallThrow = false;
		m_PendingBallThrow = default;
		m_ThrowFacingRotation = null;
		m_AnimationController?.CancelThrowAnimation();
	}
}
