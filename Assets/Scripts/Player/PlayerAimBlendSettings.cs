using UnityEngine;

/// <summary>
/// 非所持時の特殊移動待機で使用する方向差分と、入力の補間時間を管理します。
/// 身体と触手は別アセットを参照し、入力の補間時間は身体側の設定を共通で使用します。
/// </summary>
[CreateAssetMenu(menuName = "Game/Player Aim Blend Settings")]
public sealed class PlayerAimBlendSettings : ScriptableObject
{
	public static string HorizontalParameter => "SpecialMoveAimX";
	public static string VerticalParameter => "SpecialMoveAimY";
	private static readonly int m_HorizontalHash = Animator.StringToHash(HorizontalParameter);
	private static readonly int m_VerticalHash = Animator.StringToHash(VerticalParameter);
	public static int HorizontalHash => m_HorizontalHash;
	public static int VerticalHash => m_VerticalHash;

	[SerializeField] private AnimationClip m_Forward;
	[SerializeField] private AnimationClip m_Backward;
	[SerializeField] private AnimationClip m_Left;
	[SerializeField] private AnimationClip m_Right;
	[Min(0f)][SerializeField] private float m_InputBlendDuration;

	public AnimationClip Forward => m_Forward;
	public AnimationClip Backward => m_Backward;
	public AnimationClip Left => m_Left;
	public AnimationClip Right => m_Right;
	public float InputBlendDuration => m_InputBlendDuration;
	public bool IsConfigured => m_Forward != null && m_Backward != null && m_Left != null && m_Right != null;
	public static event System.Action Validated;

	private void OnValidate() => Validated?.Invoke();
}
