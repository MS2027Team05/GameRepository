using UnityEngine;

/// <summary>
/// GameScene上空の共通練習ステージと、課題の実行順序を保持します。
/// 課題ごとの進捗はプレイヤー単位に管理されます。
/// </summary>
public sealed class TutorialStage : MonoBehaviour
{
	[Tooltip("実行する課題を順番に登録してください。")]
	[SerializeField] private TutorialStep[] m_Steps;

	[Header("課題達成演出")]
	[Tooltip("達成から次の課題へ移行するまでの時間です(秒)。未設定の場合は3秒を使用します。")]
	[SerializeField, Min(0.1f)] private float m_StepCompletionDelay;

	private const float m_DefaultStepCompletionDelay = 3f;
	internal float StepCompletionDelay =>
		m_StepCompletionDelay > 0f && !float.IsInfinity(m_StepCompletionDelay)
			? m_StepCompletionDelay : m_DefaultStepCompletionDelay;

	[Header("チュートリアル接地配置")]
	[Tooltip("TutorialStage配下にある接地用ColliderのLayerを指定してください。")]
	[SerializeField] private LayerMask m_GroundLayerMask;
	[Tooltip("Player Spawn Pointから地面を検索する最大距離です。")]
	[SerializeField, Min(0f)] private float m_GroundSearchRadius;

	[Header("練習用ボール")]
	[Tooltip("Network Prefabsに登録済みのボールPrefabを指定してください。")]
	[SerializeField] private BallController m_BallPrefab;

	internal BallController BallPrefab => m_BallPrefab;

	internal bool TryResolvePlayerSpawn(TutorialStep step, CapsuleCollider capsule,
		out Vector3 position, out Quaternion rotation)
	{
		return TutorialGroundSpawn.TryResolve(transform, step, capsule,
			m_GroundLayerMask, m_GroundSearchRadius, out position, out rotation);
	}

	public int StepCount => m_Steps?.Length ?? 0;

	public bool TryGetStep(int stepIndex, out TutorialStep step)
	{
		step = null;
		if (stepIndex < 0 || stepIndex >= StepCount)
		{
			return false;
		}

		step = m_Steps[stepIndex];
		return step != null;
	}

	internal bool TryValidateConfiguration(out string error)
	{
		if (StepCount == 0)
		{
			error = "TutorialStageのStepsに課題を登録してください。";
			return false;
		}

		for (int i = 0; i < StepCount; i++)
		{
			if (!TryGetStep(i, out TutorialStep step))
			{
				error = $"TutorialStageのSteps[{i}]が未設定です。";
				return false;
			}

			if (step.UsesBall && (m_BallPrefab == null ||
				m_BallPrefab.gameObject.scene.IsValid() ||
				!m_BallPrefab.TryGetComponent<Unity.Netcode.NetworkObject>(out _)))
			{
				error = "TutorialStageのBall Prefabに登録済みのNetworkObject付きPrefabを指定してください。";
				return false;
			}

			if (!step.TryValidateConfiguration(out error))
			{
				return false;
			}
		}

		error = null;
		return true;
	}
}
