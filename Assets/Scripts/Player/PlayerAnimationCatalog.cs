using System;
using System.Collections.Generic;
using UnityEngine;

public enum EPlayerAnimation : byte
{
	None, Idle, IdleBall, Run, RunBall, SpecialMoveAim, SpecialMoveStandby, SpecialMoveJump,
	SpecialMoveFall, SpecialMovePassive, SpecialMoveLanding, ThrowSet, ThrowPlay,
	LiftUp, Catch, UltraSet, UltraCharge, UltraLock, UltraShot, UltraRunning, UltraContain, Respawn, Stun,
	// 既存の同期IDとカタログの数値を維持するため、追加動作は末尾へ置きます。
	UltraAim, SpecialMoveAirAim, SpecialMoveAirStandby, SpecialMoveAirJump,
	CatchAir, UltraAirSet, UltraAirCharge, UltraAirLock, UltraAirShot, UltraAirRunning, UltraAirContain, UltraAirAim
}

public enum EPlayerAnimationCompletion : byte { Hold, Return, Next }

/// <summary>
/// 全動作で共有する再生定義。ゲーム側の距離・移動速度・操作制限は保持しません。
/// </summary>
[Serializable]
public sealed class PlayerAnimationDefinition
{
	[SerializeField] private EPlayerAnimation m_Animation;
	[SerializeField] private string m_BodyState;
	[SerializeField] private AnimationClip m_BodyClip;
	[SerializeField] private string m_TentacleState;
	[SerializeField] private AnimationClip m_TentacleClip;
	[Header("ボール奪いの前後差分")]
	[SerializeField] private AnimationClip m_AcquisitionBodyForward;
	[SerializeField] private AnimationClip m_AcquisitionBodyBackward;
	[SerializeField] private AnimationClip m_AcquisitionBodyLeft;
	[SerializeField] private AnimationClip m_AcquisitionBodyRight;
	[SerializeField] private AnimationClip m_AcquisitionTentacleForward;
	[SerializeField] private AnimationClip m_AcquisitionTentacleBackward;
	[SerializeField] private AnimationClip m_AcquisitionTentacleLeft;
	[SerializeField] private AnimationClip m_AcquisitionTentacleRight;
	[Header("ボール所持時の差し替え(未設定なら共通)")]
	[SerializeField] private string m_BallBodyState;
	[SerializeField] private AnimationClip m_BallBodyClip;
	[SerializeField] private string m_BallTentacleState;
	[SerializeField] private AnimationClip m_BallTentacleClip;
	[SerializeField] private bool m_Loop;
	[Min(0f)][SerializeField] private float m_BlendDuration;
	[SerializeField] private EPlayerAnimationCompletion m_Completion;
	[SerializeField] private EPlayerAnimation m_NextAnimation;
	[Min(0)][SerializeField] private int m_NotifyFrame;

	public EPlayerAnimation Animation => m_Animation;
	public string BodyState => m_BodyState;
	public string TentacleState => m_TentacleState;
	public AnimationClip BodyClip => m_BodyClip;
	public AnimationClip TentacleClip => m_TentacleClip;
	public string BallBodyState => m_BallBodyState;
	public AnimationClip BallBodyClip => m_BallBodyClip;
	public string BallTentacleState => m_BallTentacleState;
	public AnimationClip BallTentacleClip => m_BallTentacleClip;
	public float Duration => m_BodyClip != null ? m_BodyClip.length : 0f;
	public bool Loop => m_Loop;
	public float BlendDuration => m_BlendDuration;
	public EPlayerAnimationCompletion Completion => m_Completion;
	public EPlayerAnimation NextAnimation => m_NextAnimation;
	public int NotifyFrame => m_NotifyFrame;
	public float NotifyDelay => m_BodyClip != null && m_BodyClip.frameRate > 0f ? m_NotifyFrame / m_BodyClip.frameRate : 0f;
	public float GetDuration(bool hasBall) => hasBall && m_BallBodyClip != null &&
		m_Animation is EPlayerAnimation.SpecialMoveStandby or EPlayerAnimation.SpecialMoveAirAim or
			EPlayerAnimation.SpecialMoveAirStandby or EPlayerAnimation.SpecialMoveAirJump ? m_BallBodyClip.length : Duration;

	public bool TryGetAcquisitionBlend(bool tentacle, out AnimationClip forward, out AnimationClip backward)
	{
		forward = tentacle ? m_AcquisitionTentacleForward : m_AcquisitionBodyForward;
		backward = tentacle ? m_AcquisitionTentacleBackward : m_AcquisitionBodyBackward;
		return forward != null && backward != null;
	}

	public (AnimationClip Left, AnimationClip Right) GetAcquisitionSideClips(bool tentacle) => tentacle
		? (m_AcquisitionTentacleLeft, m_AcquisitionTentacleRight)
		: (m_AcquisitionBodyLeft, m_AcquisitionBodyRight);

	public void GetBinding(bool tentacle, bool hasBall, out string statePath, out AnimationClip clip)
	{
		statePath = tentacle ? m_TentacleState : m_BodyState;
		clip = tentacle ? m_TentacleClip : m_BodyClip;
		if (!hasBall) return;
		string ballState = tentacle ? m_BallTentacleState : m_BallBodyState;
		AnimationClip ballClip = tentacle ? m_BallTentacleClip : m_BallBodyClip;
		if (string.IsNullOrEmpty(ballState) || ballClip == null) return;
		statePath = ballState;
		clip = ballClip;
	}
}

[CreateAssetMenu(menuName = "Game/Player Animation Catalog")]
public sealed class PlayerAnimationCatalog : ScriptableObject
{
	[SerializeField] private RuntimeAnimatorController m_BodyController;
	[SerializeField] private RuntimeAnimatorController m_TentacleController;
	[SerializeField] private PlayerAimBlendSettings m_AimBlendSettings;
	[SerializeField] private PlayerAimBlendSettings m_TentacleAimBlendSettings;
	[SerializeField] private PlayerAimBlendSettings m_BallAimBlendSettings;
	[SerializeField] private PlayerAimBlendSettings m_BallTentacleAimBlendSettings;
	[SerializeField] private PlayerAnimationDefinition[] m_Animations;
	public RuntimeAnimatorController BodyController => m_BodyController;
	public RuntimeAnimatorController TentacleController => m_TentacleController;
	public PlayerAimBlendSettings AimBlendSettings => m_AimBlendSettings;
	public PlayerAimBlendSettings TentacleAimBlendSettings => m_TentacleAimBlendSettings;
	public PlayerAimBlendSettings GetAimBlendSettings(bool tentacle, bool hasBall) => hasBall
		? (tentacle ? m_BallTentacleAimBlendSettings : m_BallAimBlendSettings)
		: (tentacle ? m_TentacleAimBlendSettings : m_AimBlendSettings);
	public IReadOnlyList<PlayerAnimationDefinition> Animations => m_Animations;
	public static event Action<PlayerAnimationCatalog> Validated;
	private readonly Dictionary<EPlayerAnimation, PlayerAnimationDefinition> m_Index = new Dictionary<EPlayerAnimation, PlayerAnimationDefinition>();
	private void OnEnable() => RebuildIndex();
	private void OnValidate() { RebuildIndex(); Validated?.Invoke(this); }
	private void RebuildIndex()
	{
		m_Index.Clear();
		if (m_Animations == null) return;
		foreach (PlayerAnimationDefinition definition in m_Animations)
			if (definition != null) m_Index[definition.Animation] = definition;
	}
	public PlayerAnimationDefinition Get(EPlayerAnimation animation) => m_Index.TryGetValue(animation, out PlayerAnimationDefinition definition) ? definition : null;
	public float GetDuration(EPlayerAnimation animation) => Get(animation)?.Duration ?? 0f;
	public static EPlayerAnimation GetAcquisitionAnimation(EBallAcquisitionPhase phase, bool airborne = false) => phase switch
	{
		EBallAcquisitionPhase.LiftUp => EPlayerAnimation.LiftUp,
		EBallAcquisitionPhase.Catch => airborne ? EPlayerAnimation.CatchAir : EPlayerAnimation.Catch,
		EBallAcquisitionPhase.Set => airborne ? EPlayerAnimation.UltraAirSet : EPlayerAnimation.UltraSet,
		EBallAcquisitionPhase.Charge => airborne ? EPlayerAnimation.UltraAirCharge : EPlayerAnimation.UltraCharge,
		EBallAcquisitionPhase.Lock => airborne ? EPlayerAnimation.UltraAirLock : EPlayerAnimation.UltraLock,
		EBallAcquisitionPhase.Shot => airborne ? EPlayerAnimation.UltraAirShot : EPlayerAnimation.UltraShot,
		EBallAcquisitionPhase.Running => airborne ? EPlayerAnimation.UltraAirRunning : EPlayerAnimation.UltraRunning,
		EBallAcquisitionPhase.Contain => airborne ? EPlayerAnimation.UltraAirContain : EPlayerAnimation.UltraContain,
		EBallAcquisitionPhase.Aim => airborne ? EPlayerAnimation.UltraAirAim : EPlayerAnimation.UltraAim,
		_ => EPlayerAnimation.None
	};
	public static EBallAcquisitionPhase GetAcquisitionPhase(EPlayerAnimation animation) => animation switch
	{
		EPlayerAnimation.LiftUp => EBallAcquisitionPhase.LiftUp,
		EPlayerAnimation.Catch or EPlayerAnimation.CatchAir => EBallAcquisitionPhase.Catch,
		EPlayerAnimation.UltraSet or EPlayerAnimation.UltraAirSet => EBallAcquisitionPhase.Set,
		EPlayerAnimation.UltraCharge or EPlayerAnimation.UltraAirCharge => EBallAcquisitionPhase.Charge,
		EPlayerAnimation.UltraLock or EPlayerAnimation.UltraAirLock => EBallAcquisitionPhase.Lock,
		EPlayerAnimation.UltraShot or EPlayerAnimation.UltraAirShot => EBallAcquisitionPhase.Shot,
		EPlayerAnimation.UltraRunning or EPlayerAnimation.UltraAirRunning => EBallAcquisitionPhase.Running,
		EPlayerAnimation.UltraContain or EPlayerAnimation.UltraAirContain => EBallAcquisitionPhase.Contain,
		EPlayerAnimation.UltraAim or EPlayerAnimation.UltraAirAim => EBallAcquisitionPhase.Aim,
		_ => EBallAcquisitionPhase.None
	};
	public static bool IsAirAcquisition(EPlayerAnimation animation) => animation >= EPlayerAnimation.CatchAir && animation <= EPlayerAnimation.UltraAirAim;
}
