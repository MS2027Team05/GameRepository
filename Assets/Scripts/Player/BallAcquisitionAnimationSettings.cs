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
	Contain,
	Aim
}

/// <summary>
/// 取得のゲーム判定値を保持し、再生時間は共通アニメーション定義から取得します。
/// </summary>
[CreateAssetMenu(menuName = "Game/Ball Acquisition Animation Settings")]
public sealed class BallAcquisitionAnimationSettings : ScriptableObject
{
	[SerializeField] private PlayerAnimationCatalog m_AnimationCatalog;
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
		GetDuration(EBallAcquisitionPhase.Running) > 0f && GetDuration(EBallAcquisitionPhase.Contain) > 0f &&
		GetDuration(EBallAcquisitionPhase.Aim) > 0f;

	public bool SupportsAirUltra => GetDuration(EBallAcquisitionPhase.Catch, true) > 0f &&
		GetDuration(EBallAcquisitionPhase.Set, true) > 0f && GetDuration(EBallAcquisitionPhase.Charge, true) > 0f &&
		GetDuration(EBallAcquisitionPhase.Lock, true) > 0f && GetDuration(EBallAcquisitionPhase.Shot, true) > 0f &&
		GetDuration(EBallAcquisitionPhase.Running, true) > 0f && GetDuration(EBallAcquisitionPhase.Contain, true) > 0f &&
		GetDuration(EBallAcquisitionPhase.Aim, true) > 0f;

	public float GetDuration(EBallAcquisitionPhase phase, bool airborne = false)
	{
		return m_AnimationCatalog != null ? m_AnimationCatalog.GetDuration(PlayerAnimationCatalog.GetAcquisitionAnimation(phase, airborne)) : 0f;
	}
}
