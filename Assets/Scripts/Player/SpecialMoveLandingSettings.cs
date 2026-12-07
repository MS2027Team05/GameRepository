using UnityEngine;

/// <summary>
/// 受け身の接地判定と移動慣性のゲーム設定を共有します。
/// </summary>
[CreateAssetMenu(menuName = "Game/Special Move Landing Settings")]
public sealed class SpecialMoveLandingSettings : ScriptableObject
{
	[SerializeField] private LayerMask m_GroundLayerMask;
	[Min(0f)][SerializeField] private float m_HandContactDistance;
	[Min(0f)][SerializeField] private float m_ProbeLift;
	[Header("受け身中の移動慣性")]
	[Min(0f)][SerializeField] private float m_MomentumDuration;
	[Min(1f)][SerializeField] private float m_MomentumSpeedMultiplier;
	[Min(1f)][SerializeField] private float m_ReverseMomentumDecayMultiplier;

	public int GroundLayerMask => m_GroundLayerMask.value;
	public float HandContactDistance => m_HandContactDistance;
	public float ProbeLift => m_ProbeLift;
	public float MomentumDuration => m_MomentumDuration;
	public float MomentumSpeedMultiplier => m_MomentumSpeedMultiplier;
	public float ReverseMomentumDecayMultiplier => m_ReverseMomentumDecayMultiplier;
	public bool IsConfigured => m_GroundLayerMask.value != 0 && m_HandContactDistance > 0f && m_ProbeLift > 0f;
}
