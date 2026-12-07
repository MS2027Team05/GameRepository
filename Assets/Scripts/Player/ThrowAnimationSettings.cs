using UnityEngine;

/// <summary>
/// 男女モデルで共用する投球クリップと、ボールを手放す再生位置を管理します。
/// </summary>
[CreateAssetMenu(menuName = "Game/Throw Animation Settings")]
public sealed class ThrowAnimationSettings : ScriptableObject
{
	[SerializeField] private AnimationClip m_SetClip;
	[SerializeField] private AnimationClip m_PlayClip;
	[Tooltip("Throw_Playの先頭を0フレームとして、ボールを手放すフレームを指定します。")]
	[Min(1)]
	[SerializeField] private int m_ReleaseFrame;

	public AnimationClip SetClip => m_SetClip;
	public AnimationClip PlayClip => m_PlayClip;
	public float SetDuration => m_SetClip != null ? m_SetClip.length : 0f;
	public float PlayDuration => m_PlayClip != null ? m_PlayClip.length : 0f;
	public int ReleaseFrame => m_ReleaseFrame;
	public float ReleaseDelay => m_PlayClip != null && m_PlayClip.frameRate > 0f ? m_ReleaseFrame / m_PlayClip.frameRate : 0f;
	public bool IsConfigured => SetDuration > 0f && PlayDuration > 0f &&
		ReleaseDelay > 0f && ReleaseDelay <= PlayDuration;
}
