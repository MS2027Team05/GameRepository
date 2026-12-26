using UnityEngine;

public sealed partial class PlayerAnimationController
{
	private Animator m_StepAnimator;
	private Transform m_LeftToe;
	private Transform m_RightToe;
	private bool m_LeftContact;
	private bool m_RightContact;
	private bool m_SamplingFeet;
	private IGroundDetector m_StepGround;
	private CapsuleCollider m_StepCapsule;
	private float m_LastSupportedTime;
	private bool m_PendingFootstep;
	private Vector3 m_PendingFootPosition;

	/// <summary>アニメーション適用後、左右それぞれの足先が移動面に入った瞬間を所有端末で検出します。</summary>
	private void SampleFootsteps()
	{
		if (!IsSpawned || !IsOwner || !IsMoving || m_StepGround == null || m_StepCapsule == null || m_PlayerController == null || !m_PlayerController.IsIdle)
		{
			m_SamplingFeet = false;
			m_PendingFootstep = false;
			return;
		}
		Animator animator = GetActivePlayerAnimator();
		if (animator == null) return;
		if (animator != m_StepAnimator)
		{
			m_StepAnimator = animator;
			m_PendingFootstep = false;
			m_LeftToe = null;
			m_RightToe = null;
			if (animator.isHuman)
			{
				m_LeftToe = animator.GetBoneTransform(HumanBodyBones.LeftToes) ?? animator.GetBoneTransform(HumanBodyBones.LeftFoot);
				m_RightToe = animator.GetBoneTransform(HumanBodyBones.RightToes) ?? animator.GetBoneTransform(HumanBodyBones.RightFoot);
			}
			else
			{
				foreach (Transform bone in animator.GetComponentsInChildren<Transform>(true))
				{
					if (bone.name.EndsWith("foot_L0_0_jnt", System.StringComparison.OrdinalIgnoreCase)) m_LeftToe = bone;
					if (bone.name.EndsWith("foot_R0_0_jnt", System.StringComparison.OrdinalIgnoreCase)) m_RightToe = bone;
				}
			}
			m_SamplingFeet = false;
		}
		// 角で移動側の接地が一時的に切れた場合だけ、次の物理更新まで足を下ろした状態を覚えます。
		bool supported = m_StepGround.IsGrounded;
		if (supported)
		{
			m_LastSupportedTime = Time.time;
		}
		else if (!m_SamplingFeet || Time.time - m_LastSupportedTime > 2f * Time.fixedDeltaTime)
		{
			m_SamplingFeet = false;
			m_PendingFootstep = false;
			return;
		}

		bool left = FootIsDown(m_LeftToe, m_LeftContact);
		bool right = FootIsDown(m_RightToe, m_RightContact);
		if (m_SamplingFeet && ((left && !m_LeftContact) || (right && !m_RightContact)))
		{
			m_PendingFootPosition = left && !m_LeftContact ? m_LeftToe.position : m_RightToe.position;
			m_PendingFootstep = true;
		}
		if (supported && m_PendingFootstep)
		{
			m_PlayerController.EmitMovementSound(EGameSound.Footstep, m_PendingFootPosition);
			m_PendingFootstep = false;
		}
		m_LeftContact = left;
		m_RightContact = right;
		m_SamplingFeet = true;
	}

	/// <summary>移動側が接地を確認したうえで、カプセル底面に対する足の高さから踏み込みを検出します。</summary>
	private bool FootIsDown(Transform toe, bool wasDown)
	{
		if (toe == null) return false;
		// キャラクター自身の座標なら、床から壁へ姿勢が変わっても同じ歩行姿勢は同じ高さになります。
		float sole = m_StepCapsule.center.y - m_StepCapsule.height * 0.5f;
		float height = transform.InverseTransformPoint(toe.position).y - sole;
		return height <= (wasDown ? 0.16f : 0.10f);
	}
}
