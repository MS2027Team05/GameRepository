using UnityEngine;

/// <summary>
/// 使用中のモデルと特殊移動の段階に応じて、電撃の始点となるボーンを選択します。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerChainStartAnchors : MonoBehaviour
{
	[SerializeField] private Transform m_ManTentacleStart;
	[SerializeField] private Transform m_WomanTentacleStart;
	[SerializeField] private Transform m_ManDeviceBodyStart;
	[SerializeField] private Transform m_WomanDeviceBodyStart;

	private PlayerAppearance m_Appearance;
	private PlayerNetworkProfile m_Profile;
	private PlayerAnimationController m_Animation;

	public Transform TentacleStartPoint => SelectStartPoint(m_ManTentacleStart, m_WomanTentacleStart);
	public Transform SpecialMoveStartPoint => m_Animation != null && m_Animation.IsSpecialMoveJumping
		? TentacleStartPoint : SelectStartPoint(m_ManDeviceBodyStart, m_WomanDeviceBodyStart);

	private void Awake()
	{
		m_Appearance = GetComponent<PlayerAppearance>();
		m_Profile = GetComponent<PlayerNetworkProfile>();
		m_Animation = GetComponent<PlayerAnimationController>();
	}

	private Transform SelectStartPoint(Transform man, Transform woman)
	{
		ECharacterType character = m_Appearance != null && m_Appearance.HasAppliedCharacterType
			? m_Appearance.CurrentCharacterType
			: m_Profile != null ? m_Profile.CharacterType : ECharacterType.Man;
		Transform anchor = character == ECharacterType.Woman ? woman : man;
		return anchor != null ? anchor : transform;
	}
}
