using System;
using UnityEngine;

/// <summary>
/// 受け身中の両手首の接地をOwnerで検出し、着地復帰と行動制限を連携します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	[Serializable]
	private struct LandingHands
	{
		[SerializeField] private Animator m_Animator;
		[SerializeField] private Transform m_RightWrist;
		[SerializeField] private Transform m_LeftWrist;

		public Animator Animator => m_Animator;
		public Transform RightWrist => m_RightWrist;
		public Transform LeftWrist => m_LeftWrist;
	}

	private static readonly int m_SpecialMovePassiveHash = Animator.StringToHash("Base Layer.SpecialMovePassive");
	[Header("受け身と着地復帰")]
	[SerializeField] private SpecialMoveLandingSettings m_LandingSettings;
	[SerializeField] private LandingHands[] m_LandingHands;
	private readonly RaycastHit[] m_HandContactHits = new RaycastHit[8];
	private IGroundDetector m_LandingGroundDetector;
	private Animator m_LastHandAnimator;
	private Vector3 m_PreviousRightWrist;
	private Vector3 m_PreviousLeftWrist;
	private bool m_RightHandTouched;
	private bool m_LeftHandTouched;
	private bool m_LandingRecoveryWasActive;

	public event Action LandingRecoveryChanged;
	public bool IsLandingRecovery => m_LandingSettings != null && m_LandingSettings.IsConfigured &&
		(m_LocalSpecialMoveState.m_Phase == ESpecialMoveAnimationPhase.Passive ||
			m_LocalSpecialMoveState.m_Phase == ESpecialMoveAnimationPhase.Landing);

	private void InitializeLandingAnimation() => m_LandingGroundDetector = GetComponent<IGroundDetector>();

	private void RefreshLandingRecoveryState()
	{
		bool active = IsLandingRecovery;
		if (m_LandingRecoveryWasActive == active) return;
		m_LandingRecoveryWasActive = active;
		ResetLandingHandContact();
		LandingRecoveryChanged?.Invoke();
	}

	private void ResetLandingHandContact()
	{
		m_LastHandAnimator = null;
		m_RightHandTouched = false;
		m_LeftHandTouched = false;
	}

	private void UpdateLandingRecovery()
	{
		if (!CanControlThrow || !IsLandingRecovery || IsRespawning || IsStunPlaying ||
			m_LandingSettings == null || !m_LandingSettings.IsConfigured) return;
		if (m_LocalSpecialMoveState.m_Phase == ESpecialMoveAnimationPhase.Landing)
		{
			if (SpecialMoveTime - m_LocalSpecialMoveState.m_StartedAt >= m_LandingSettings.LandingDuration)
				SetSpecialMovePhase(ESpecialMoveAnimationPhase.None);
			return;
		}
		// 足場の端などで両手が届かなくても、受け身が終われば着地復帰へ進めます。
		if (SpecialMoveTime - m_LocalSpecialMoveState.m_StartedAt >= m_LandingSettings.PassiveDuration)
		{
			SetSpecialMovePhase(ESpecialMoveAnimationPhase.Landing);
			return;
		}
		if (m_LandingHands == null) return;
		foreach (LandingHands hands in m_LandingHands)
		{
			if (!IsAnimatorActive(hands.Animator) || hands.RightWrist == null || hands.LeftWrist == null) continue;
			Vector3 right = hands.RightWrist.position, left = hands.LeftWrist.position;
			if (m_LastHandAnimator != hands.Animator)
			{
				m_LastHandAnimator = hands.Animator;
				m_PreviousRightWrist = right;
				m_PreviousLeftWrist = left;
			}
			Vector3 normal = m_LandingGroundDetector != null ? m_LandingGroundDetector.CurrentGroundNormal : transform.up;
			normal = normal.sqrMagnitude > 0f ? normal.normalized : transform.up;
			m_RightHandTouched |= HasHandContact(right, m_PreviousRightWrist, normal);
			m_LeftHandTouched |= HasHandContact(left, m_PreviousLeftWrist, normal);
			m_PreviousRightWrist = right;
			m_PreviousLeftWrist = left;
			if (m_RightHandTouched && m_LeftHandTouched) SetSpecialMovePhase(ESpecialMoveAnimationPhase.Landing);
			return;
		}
	}

	private bool HasHandContact(Vector3 position, Vector3 previous, Vector3 normal)
	{
		// フレーム間で手首が面を通り越しても、直前の高さから接地を確認します。
		float lift = m_LandingSettings.ProbeLift + Mathf.Max(0f, Vector3.Dot(previous - position, normal));
		int count = Physics.RaycastNonAlloc(position + normal * lift, -normal, m_HandContactHits,
			lift + m_LandingSettings.HandContactDistance, m_LandingSettings.GroundLayerMask, QueryTriggerInteraction.Ignore);
		for (int index = 0; index < count; index++)
		{
			RaycastHit hit = m_HandContactHits[index];
			if (hit.collider == null || hit.collider.transform.IsChildOf(transform) || Vector3.Dot(hit.normal, normal) <= 0f) continue;
			if (Vector3.Dot(position - hit.point, normal) <= m_LandingSettings.HandContactDistance) return true;
		}
		return false;
	}
}
