/// <summary>
/// 復帰モーションと試合進行の制限を組み合わせ、入力と物理制御の許可を管理します。
/// </summary>
public partial class PlayerController
{
	public bool CanPerformActions => m_IsMatchActionEnabled &&
		(m_AnimationController == null || !m_AnimationController.IsRespawning);

	private void InitializeRespawnControl()
	{
		if (m_AnimationController != null) m_AnimationController.RespawnAnimationChanged += RefreshActionAvailability;
	}

	private void RefreshActionAvailability()
	{
		if (IsSpawned && !IsOwner) return;
		bool allowed = CanPerformActions;
		m_InputReceiver?.SetInputAllowed(allowed);
		m_AimGuide?.SetConstantReticleActive(allowed && !IsStunned);
		if (m_MatchRigidbody == null) return;
		if (!m_MatchRigidbody.isKinematic)
		{
			m_MatchRigidbody.linearVelocity = UnityEngine.Vector3.zero;
			m_MatchRigidbody.angularVelocity = UnityEngine.Vector3.zero;
		}
		m_MatchRigidbody.isKinematic = !allowed;
	}
}
