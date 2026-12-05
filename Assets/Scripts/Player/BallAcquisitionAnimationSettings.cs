using UnityEngine;

/// <summary>
/// ボール取得の再生段階です。プレイヤーとテンタクルで同じ段階を共有します。
/// </summary>
public enum EBallAcquisitionPhase : byte
{
	None,
	LiftUp,
	Catch,
	Set,
	Charge,
	Lock,
	Shot,
	Running,
	Contain
}

/// <summary>
/// 取得クリップの再生時間と、Contain開始距離を共通管理します。
/// </summary>
[CreateAssetMenu(menuName = "Game/Ball Acquisition Animation Settings")]
public sealed class BallAcquisitionAnimationSettings : ScriptableObject
{
	[SerializeField] private AnimationClip m_LiftUp;
	[SerializeField] private AnimationClip m_Catch;
	[SerializeField] private AnimationClip m_Set;
	[SerializeField] private AnimationClip m_Charge;
	[SerializeField] private AnimationClip m_Lock;
	[SerializeField] private AnimationClip m_Shot;
	[SerializeField] private AnimationClip m_Running;
	[SerializeField] private AnimationClip m_Contain;
	[Tooltip("ボールと所持ジョイントの距離がこの値以下になるとContainを開始します。")]
	[Min(0.01f)][SerializeField] private float m_ContainStartDistance;
	[Tooltip("接触取得時に、置かれたボールとして扱う速度の上限です(m/s)。")]
	[Min(0f)][SerializeField] private float m_StationarySpeedThreshold;

	public float ContainStartDistance => m_ContainStartDistance;
	public float StationarySpeedThreshold => m_StationarySpeedThreshold;
	public bool IsConfigured => m_ContainStartDistance > 0f &&
		GetDuration(EBallAcquisitionPhase.LiftUp) > 0f && GetDuration(EBallAcquisitionPhase.Catch) > 0f &&
		GetDuration(EBallAcquisitionPhase.Set) > 0f && GetDuration(EBallAcquisitionPhase.Charge) > 0f &&
		GetDuration(EBallAcquisitionPhase.Lock) > 0f && GetDuration(EBallAcquisitionPhase.Shot) > 0f &&
		GetDuration(EBallAcquisitionPhase.Running) > 0f && GetDuration(EBallAcquisitionPhase.Contain) > 0f;

	public float GetDuration(EBallAcquisitionPhase phase)
	{
		AnimationClip clip = phase switch
		{
			EBallAcquisitionPhase.LiftUp => m_LiftUp,
			EBallAcquisitionPhase.Catch => m_Catch,
			EBallAcquisitionPhase.Set => m_Set,
			EBallAcquisitionPhase.Charge => m_Charge,
			EBallAcquisitionPhase.Lock => m_Lock,
			EBallAcquisitionPhase.Shot => m_Shot,
			EBallAcquisitionPhase.Running => m_Running,
			EBallAcquisitionPhase.Contain => m_Contain,
			_ => null
		};
		return clip != null ? clip.length : 0f;
	}
}
