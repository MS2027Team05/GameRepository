using UnityEngine;

/// <summary>
/// リプレイ表示用アクターの身体・触手Animatorと触手メッシュへ、
/// 記録済みのアニメーションスナップショットを適用します。
/// </summary>
public sealed class ReplayPlayerAnimationDriver
{
	private struct PlaybackTarget
	{
		public PlayerAnimationPlayback m_Playback;
		public RuntimeAnimatorController m_Controller;
		public int m_ThrowLayerIndex;
		public int m_CatchLayerIndex;
		public int m_StunLayerIndex;
	}

	private readonly Animator[] m_BodyAnimators;
	private readonly Animator[] m_TentacleAnimators;
	private readonly TentacleMeshController m_TentacleMeshController;
	private readonly PlaybackTarget[] m_Targets;

	public ReplayPlayerAnimationDriver(
		Animator[] bodyAnimators,
		Animator[] tentacleAnimators,
		TentacleMeshController tentacleMeshController)
	{
		m_BodyAnimators = bodyAnimators;
		m_TentacleAnimators = tentacleAnimators;
		m_TentacleMeshController = tentacleMeshController;

		int bodyCount = bodyAnimators != null ? bodyAnimators.Length : 0;
		int tentacleCount = tentacleAnimators != null ? tentacleAnimators.Length : 0;
		m_Targets = new PlaybackTarget[bodyCount + tentacleCount];

		for (int i = 0; i < bodyCount; i++)
		{
			m_Targets[i] = CreateTarget(bodyAnimators[i], false);
		}

		for (int i = 0; i < tentacleCount; i++)
		{
			m_Targets[bodyCount + i] = CreateTarget(tentacleAnimators[i], true);
		}
	}

	/// <summary>
	/// 記録された全レイヤー状態と方向ブレンドを、現在のリプレイ再生時刻で即時評価します。
	/// </summary>
	public void ApplySnapshot(in ReplayPlayerAnimationSnapshot snapshot, PlayerAnimationCatalog catalog)
	{
		if (!snapshot.m_IsValid || catalog == null)
		{
			return;
		}

		double sampleTime = snapshot.m_SampleTime;
		bool hasBall = snapshot.m_HasBall;
		bool anyUpdated = false;

		for (int i = 0; i < m_Targets.Length; i++)
		{
			ref PlaybackTarget target = ref m_Targets[i];
			PlayerAnimationPlayback playback = target.m_Playback;
			if (playback == null || !playback.IsActive)
			{
				continue;
			}

			Animator animator = playback.Animator;
			if (!Mathf.Approximately(animator.speed, 0f))
			{
				// リプレイ再生倍率・補間時刻と二重進行しないよう、Animator自身の時間進行を止めます。
				animator.speed = 0f;
			}

			RefreshLayerIndicesIfNeeded(ref target, animator);

			bool changed = playback.SetAimBlendInput(snapshot.m_AimBlendInput);
			changed |= playback.Render(0, snapshot.m_BaseState, catalog, sampleTime, true, hasBall);
			changed |= playback.Render(target.m_ThrowLayerIndex, snapshot.m_ThrowState, catalog, sampleTime, true, hasBall);
			changed |= playback.Render(target.m_CatchLayerIndex, snapshot.m_AcquisitionState, catalog, sampleTime, true, hasBall);
			changed |= playback.Render(target.m_StunLayerIndex, snapshot.m_StunState, catalog, sampleTime, true, hasBall);
			playback.Evaluate(changed);
			anyUpdated = true;
		}

		if (anyUpdated && m_TentacleMeshController != null)
		{
			m_TentacleMeshController.RefreshMesh();
		}
	}

	/// <summary>
	/// 全Animatorの再生速度・レイヤー重み・ステートを初期状態(Idle)へ戻します。
	/// </summary>
	public void ResetToIdle(int idleStateHash, int baseLayerIndex)
	{
		ResetAnimatorArray(m_BodyAnimators, idleStateHash, baseLayerIndex);
		ResetAnimatorArray(m_TentacleAnimators, idleStateHash, baseLayerIndex);

		if (m_TentacleMeshController != null)
		{
			m_TentacleMeshController.RefreshMesh();
		}
	}

	private static PlaybackTarget CreateTarget(Animator animator, bool isTentacle)
	{
		return new PlaybackTarget
		{
			m_Playback = new PlayerAnimationPlayback(animator, isTentacle),
			m_Controller = null,
			m_ThrowLayerIndex = -1,
			m_CatchLayerIndex = -1,
			m_StunLayerIndex = -1
		};
	}

	private static void RefreshLayerIndicesIfNeeded(ref PlaybackTarget target, Animator animator)
	{
		RuntimeAnimatorController controller = animator.runtimeAnimatorController;
		if (target.m_Controller == controller)
		{
			return;
		}

		target.m_Controller = controller;
		target.m_ThrowLayerIndex = animator.GetLayerIndex("Throw Layer");
		target.m_CatchLayerIndex = animator.GetLayerIndex("Catch Layer");
		target.m_StunLayerIndex = animator.GetLayerIndex("Stun Layer");
	}

	private static void ResetAnimatorArray(Animator[] animators, int idleStateHash, int baseLayerIndex)
	{
		if (animators == null)
		{
			return;
		}

		for (int i = 0; i < animators.Length; i++)
		{
			Animator animator = animators[i];
			if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
			{
				continue;
			}

			animator.speed = 1f;
			animator.Rebind();

			int layerCount = animator.layerCount;
			for (int layer = baseLayerIndex + 1; layer < layerCount; layer++)
			{
				animator.SetLayerWeight(layer, 0f);
			}

			if (animator.HasState(baseLayerIndex, idleStateHash))
			{
				animator.Play(idleStateHash, baseLayerIndex, 0f);
			}

			animator.Update(0f);
		}
	}
}
