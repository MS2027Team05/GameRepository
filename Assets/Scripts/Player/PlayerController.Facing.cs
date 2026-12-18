using UnityEngine;

/// <summary>
/// 投球・特殊移動・ボール奪取の構えで、移動方向とは独立した体の向きを提供します。
/// </summary>
public partial class PlayerController
{
	/// <summary>
	/// 構え中はカメラ、解放後の待機・投球中は解放時の向きを返します。
	/// </summary>
	public bool TryGetFacingRotation(out Quaternion rotation)
	{
		rotation = default;
		if ((IsSpawned && !IsOwner) || !CanPerformActions || IsStunned || m_AnimationController == null) return false;
		if (m_AnimationController.IsThrowAiming && m_IsSubActionHeld &&
			m_BallCarrier != null && m_BallCarrier.HasBall)
		{
			rotation = GetAimRotation();
			return true;
		}
		if (m_AnimationController.IsThrowPlaying && m_ThrowFacingRotation.HasValue)
		{
			rotation = m_ThrowFacingRotation.Value;
			return true;
		}
		if (m_AnimationController.IsAcquisitionAiming && m_IsSubActionHeld && m_IsChargingElectric)
		{
			rotation = GetAimRotation();
			return true;
		}
		if (m_AnimationController.IsSpecialMoveAiming && (m_IsMoveActionHeld || m_IsMoveActionPending))
		{
			rotation = m_IsMoveActionHeld ? GetAimRotation() : m_ReleasedMoveAimRotation;
			return true;
		}
		return false;
	}

	private Quaternion GetAimRotation()
	{
		Camera mainCamera = Camera.main;
		if (mainCamera != null) return mainCamera.transform.rotation;
		return m_PlayerCameraObject != null ? m_PlayerCameraObject.transform.rotation : transform.rotation;
	}
}
