using UnityEngine;

/// <summary>
/// 受け身中の追加慣性を通常の歩行加減速から分離して管理します。
/// </summary>
public partial class PlayerSurfaceMover
{
	[Header("受け身の移動設定")]
	[SerializeField] private SpecialMoveLandingSettings m_LandingSettings;
	private Vector3 m_LandingMomentumDirection;
	private Vector3 m_AppliedLandingMomentum;
	private float m_LandingMomentumRemaining;
	private float m_LandingMomentumSpeed;

	public void BeginLandingMomentum(Vector3 direction)
	{
		CancelLandingMomentum();
		if (m_Rigidbody == null || m_Rigidbody.isKinematic || m_LandingSettings == null ||
			m_LandingSettings.MomentumDuration <= 0f || m_LandingSettings.MomentumSpeedMultiplier < 1f ||
			m_GroundDetector == null || !m_GroundDetector.IsGrounded) return;
		Vector3 normal = m_GroundDetector.CurrentGroundNormal;
		direction = Vector3.ProjectOnPlane(direction, normal);
		if (direction.sqrMagnitude < 0.0001f) direction = Vector3.ProjectOnPlane(transform.up, normal);
		if (direction.sqrMagnitude < 0.0001f) return;
		m_LandingMomentumDirection = direction.normalized;
		float speed = (m_GroundMoveSpeed > 0f ? m_GroundMoveSpeed : 10f) * m_SpeedMultiplier;
		m_LandingMomentumSpeed = speed * (m_LandingSettings.MomentumSpeedMultiplier - 1f);
		m_LandingMomentumRemaining = m_LandingSettings.MomentumDuration;
		m_AppliedLandingMomentum = m_LandingMomentumDirection * m_LandingMomentumSpeed;
		// 着地処理が設定した移動床の速度を保ち、通常走行分と追加慣性分を与えます。
		m_Rigidbody.linearVelocity += m_LandingMomentumDirection * speed + m_AppliedLandingMomentum;
		m_LastMoveDirection = m_LandingMomentumDirection;
		m_LastPlaneSpeed = speed + m_LandingMomentumSpeed;
		m_HasPreviousGroundNormal = false;
	}

	public void CancelLandingMomentum()
	{
		m_LandingMomentumRemaining = 0f;
		m_AppliedLandingMomentum = Vector3.zero;
	}

	private Vector3 UpdateLandingMomentum(Vector3 normal, Vector3 requestedMoveDirection)
	{
		if (m_LandingMomentumRemaining <= 0f || m_LandingSettings == null)
		{
			m_AppliedLandingMomentum = Vector3.zero;
			return Vector3.zero;
		}
		Vector3 direction = Vector3.ProjectOnPlane(m_LandingMomentumDirection, normal);
		if (direction.sqrMagnitude < 0.0001f)
		{
			CancelLandingMomentum();
			return Vector3.zero;
		}
		direction.Normalize();
		float decay = Vector3.Dot(requestedMoveDirection, direction) < 0f
			? Mathf.Max(1f, m_LandingSettings.ReverseMomentumDecayMultiplier) : 1f;
		m_LandingMomentumRemaining = Mathf.Max(0f, m_LandingMomentumRemaining - Time.fixedDeltaTime * decay);
		float weight = Mathf.SmoothStep(0f, 1f, m_LandingMomentumRemaining / m_LandingSettings.MomentumDuration);
		m_AppliedLandingMomentum = direction * (m_LandingMomentumSpeed * weight);
		return m_AppliedLandingMomentum;
	}
}
