using System;
using UnityEngine;

/// <summary>
/// 受け身中、未所持なら両手首、所持中ならボール表面の接地を検出します。
/// アニメーションの再生や同期は変更しません。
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
	private PlayerBallCarrier m_BallCarrier;
	private Animator m_LastAnimator;
	private Vector3 m_PreviousRight;
	private Vector3 m_PreviousLeft;
	private bool m_RightTouched;
	private bool m_LeftTouched;
	private bool m_WasHoldingBall;
	private Transform m_LastHoldPoint;
	private Vector3 m_PreviousBall;
	private bool m_HasPreviousBall;
	private void Awake()
	{
		m_GroundDetector = GetComponent<IGroundDetector>();
		m_BallCarrier = GetComponent<PlayerBallCarrier>();
	}
	public void ResetContact()
	{
		m_LastAnimator = null; m_RightTouched = false; m_LeftTouched = false;
		m_LastHoldPoint = null; m_HasPreviousBall = false; m_WasHoldingBall = false;
	}
	public bool HasLandingContact(bool hasBall)
	{
		// 受け身中に取得・解放した場合、前の判定対象の接地履歴を引き継ぎません。
		if (m_WasHoldingBall != hasBall) { ResetContact(); m_WasHoldingBall = hasBall; }
		if (!hasBall) return AreBothHandsTouching();
		if (m_Settings == null || !m_Settings.IsConfigured || m_BallCarrier == null ||
			!m_BallCarrier.TryGetHeldBallSphere(out Vector3 center, out float radius))
		{
			m_HasPreviousBall = false;
			return false;
		}
		Transform holdPoint = m_BallCarrier.BallHoldPoint;
		if (!m_HasPreviousBall || m_LastHoldPoint != holdPoint) m_PreviousBall = center;
		m_LastHoldPoint = holdPoint; m_HasPreviousBall = true;
		bool touching = HasContact(center, m_PreviousBall, GroundNormal(), radius);
		m_PreviousBall = center;
		return touching;
	}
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
			Vector3 normal = GroundNormal();
			m_RightTouched |= HasContact(right, m_PreviousRight, normal);
			m_LeftTouched |= HasContact(left, m_PreviousLeft, normal);
			m_PreviousRight = right; m_PreviousLeft = left;
			return m_RightTouched && m_LeftTouched;
		}
		return false;
	}
	private Vector3 GroundNormal()
	{
		Vector3 normal = m_GroundDetector != null ? m_GroundDetector.CurrentGroundNormal : transform.up;
		return normal.sqrMagnitude > 0f ? normal.normalized : transform.up;
	}
	private bool HasContact(Vector3 position, Vector3 previous, Vector3 normal, float radius = 0f)
	{
		// 球は半径分も持ち上げ、表面が地面へ入り込んだフレームでも上方から判定します。
		float lift = radius + m_Settings.ProbeLift + Mathf.Max(0f, Vector3.Dot(previous - position, normal));
		int count = radius > 0f
			? Physics.SphereCastNonAlloc(position + normal * lift, radius, -normal, m_Hits,
				lift + m_Settings.HandContactDistance, m_Settings.GroundLayerMask, QueryTriggerInteraction.Ignore)
			: Physics.RaycastNonAlloc(position + normal * lift, -normal, m_Hits,
				lift + m_Settings.HandContactDistance, m_Settings.GroundLayerMask, QueryTriggerInteraction.Ignore);
		for (int index = 0; index < count; index++)
		{
			RaycastHit hit = m_Hits[index];
			if (hit.collider == null || hit.collider.transform.IsChildOf(transform) || Vector3.Dot(hit.normal, normal) <= 0f) continue;
			if (hit.distance <= lift + m_Settings.HandContactDistance) return true;
		}
		return false;
	}
}
