/// <summary>
/// 復帰モーションと試合進行の制限を組み合わせ、入力と物理制御の許可を管理します。
/// </summary>
public partial class PlayerController
{
	public bool CanPerformActions => m_IsMatchActionEnabled &&
		(m_AnimationController == null || (!m_AnimationController.IsRespawning && !m_AnimationController.IsLandingRecovery));
	private bool CanUpdateMovementPhysics => m_IsMatchActionEnabled &&
		(m_AnimationController == null || !m_AnimationController.IsRespawning);

	private void InitializeRespawnControl()
	{
		if (m_AnimationController != null)
		{
			m_AnimationController.RespawnAnimationChanged += RefreshActionAvailability;
			m_AnimationController.LandingRecoveryChanged += RefreshActionAvailability;
		}
	}

	private void RefreshActionAvailability()
	{
		if (IsSpawned && !IsOwner) return;
		bool allowed = CanPerformActions;
		bool movementAllowed = CanUpdateMovementPhysics;
		if (!movementAllowed)
		{
			m_SurfaceMover?.CancelLandingMomentum();
			m_SurfaceMover?.SetMoveInput(UnityEngine.Vector2.zero, transform);
		}
		// 移動入力を取得し続け、投球や特殊移動の可否は各行動の受付側で判定します。
		m_InputReceiver?.SetInputAllowed(movementAllowed);
		m_AimGuide?.SetConstantReticleActive(allowed && !IsStunned);
		if (m_MatchRigidbody == null) return;
		if (!movementAllowed && !m_MatchRigidbody.isKinematic)
		{
			m_MatchRigidbody.linearVelocity = UnityEngine.Vector3.zero;
			m_MatchRigidbody.angularVelocity = UnityEngine.Vector3.zero;
		}
		m_MatchRigidbody.isKinematic = !movementAllowed;
	}
}
