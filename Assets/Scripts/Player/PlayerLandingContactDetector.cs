using System;
using UnityEngine;

/// <summary>
/// 受け身の両手首の接地だけを検出します。アニメーションの再生や同期は変更しません。
/// </summary>
public sealed class PlayerLandingContactDetector : MonoBehaviour
{
	[Serializable]
	private struct HandBinding
	{
		[SerializeField] private Animator m_Animator;
		[SerializeField] private Transform m_RightWrist;
		[SerializeField] private Transform m_LeftWrist;
		public Animator Animator => m_Animator;
		public Transform RightWrist => m_RightWrist;
		public Transform LeftWrist => m_LeftWrist;
	}
	[SerializeField] private SpecialMoveLandingSettings m_Settings;
	[SerializeField] private HandBinding[] m_Hands;
	private readonly RaycastHit[] m_Hits = new RaycastHit[8];
	private IGroundDetector m_GroundDetector;
	private Animator m_LastAnimator;
	private Vector3 m_PreviousRight;
	private Vector3 m_PreviousLeft;
	private bool m_RightTouched;
	private bool m_LeftTouched;
	private void Awake() => m_GroundDetector = GetComponent<IGroundDetector>();
	public void ResetContact() { m_LastAnimator = null; m_RightTouched = false; m_LeftTouched = false; }
	public bool AreBothHandsTouching()
	{
		if (m_Settings == null || !m_Settings.IsConfigured || m_Hands == null) return false;
		foreach (HandBinding hands in m_Hands)
		{
			if (hands.Animator == null || !hands.Animator.isActiveAndEnabled || hands.RightWrist == null || hands.LeftWrist == null) continue;
			Vector3 right = hands.RightWrist.position, left = hands.LeftWrist.position;
			if (m_LastAnimator != hands.Animator)
			{
				m_LastAnimator = hands.Animator; m_PreviousRight = right; m_PreviousLeft = left;
			}
			Vector3 normal = m_GroundDetector != null ? m_GroundDetector.CurrentGroundNormal : transform.up;
			normal = normal.sqrMagnitude > 0f ? normal.normalized : transform.up;
			m_RightTouched |= HasContact(right, m_PreviousRight, normal);
			m_LeftTouched |= HasContact(left, m_PreviousLeft, normal);
			m_PreviousRight = right; m_PreviousLeft = left;
			return m_RightTouched && m_LeftTouched;
		}
		return false;
	}
	private bool HasContact(Vector3 position, Vector3 previous, Vector3 normal)
	{
		float lift = m_Settings.ProbeLift + Mathf.Max(0f, Vector3.Dot(previous - position, normal));
		int count = Physics.RaycastNonAlloc(position + normal * lift, -normal, m_Hits,
			lift + m_Settings.HandContactDistance, m_Settings.GroundLayerMask, QueryTriggerInteraction.Ignore);
		for (int index = 0; index < count; index++)
		{
			RaycastHit hit = m_Hits[index];
			if (hit.collider == null || hit.collider.transform.IsChildOf(transform) || Vector3.Dot(hit.normal, normal) <= 0f) continue;
			if (Vector3.Dot(position - hit.point, normal) <= m_Settings.HandContactDistance) return true;
		}
		return false;
	}
}
