using UnityEngine;

/// <summary>
/// 受け身から着地復帰へ切り替える際の再生時間と接地判定を共有します。
/// </summary>
[CreateAssetMenu(menuName = "Game/Special Move Landing Settings")]
public sealed class SpecialMoveLandingSettings : ScriptableObject
{
	[SerializeField] private AnimationClip m_PassiveClip;
	[SerializeField] private AnimationClip m_LandingClip;
	[SerializeField] private LayerMask m_GroundLayerMask;
	[Min(0f)][SerializeField] private float m_HandContactDistance;
	[Min(0f)][SerializeField] private float m_ProbeLift;
	[Header("受け身中の移動慣性")]
	[Min(0f)][SerializeField] private float m_MomentumDuration;
	[Min(1f)][SerializeField] private float m_MomentumSpeedMultiplier;
	[Min(1f)][SerializeField] private float m_ReverseMomentumDecayMultiplier;

	public float PassiveDuration => m_PassiveClip != null ? m_PassiveClip.length : 0f;
	public float LandingDuration => m_LandingClip != null ? m_LandingClip.length : 0f;
	public int GroundLayerMask => m_GroundLayerMask.value;
	public float HandContactDistance => m_HandContactDistance;
	public float ProbeLift => m_ProbeLift;
	public float MomentumDuration => m_MomentumDuration;
	public float MomentumSpeedMultiplier => m_MomentumSpeedMultiplier;
	public float ReverseMomentumDecayMultiplier => m_ReverseMomentumDecayMultiplier;
	public bool IsConfigured => m_PassiveClip != null && m_PassiveClip.length > 0f &&
		LandingDuration > 0f && m_GroundLayerMask.value != 0 && m_HandContactDistance > 0f && m_ProbeLift > 0f;
}
