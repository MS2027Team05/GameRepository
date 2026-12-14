using System;
using UnityEngine;

/// <summary>
/// ゴール範囲へのボール本体の進入をサーバー側で通知します。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Collider))]
public class GoalArea : MonoBehaviour
{
	private const float m_MaxSweepStepDistanceSqr = 2500.0f;

	/// <summary>
	/// ネットワーク生成済みのボール本体が進入した際に通知します。
	/// </summary>
	public event Action<BallController> BallEntered;

	private Collider m_AreaCollider;
	private BallController m_TrackedBall;
	private Vector3 m_PreviousBallPosition;
	private bool m_HasPreviousBallPosition;

	private void Awake()
	{
		Collider[] colliders = GetComponents<Collider>();
		if (colliders.Length != 1 || !colliders[0].isTrigger)
		{
			Debug.LogError("[GoalArea] 同じオブジェクトにIs Triggerを有効にしたColliderを1つ設定してください。", this);
			enabled = false;
			return;
		}

		m_AreaCollider = colliders[0];
	}

	private void OnDisable()
	{
		m_HasPreviousBallPosition = false;
	}

	private void FixedUpdate()
	{
		if (!isActiveAndEnabled || m_AreaCollider == null)
		{
			return;
		}

		MatchManager matchManager = MatchManager.Instance;
		if (matchManager == null ||
			!matchManager.IsSpawned ||
			!matchManager.IsServer ||
			matchManager.MatchState != MatchManager.EMatchState.Playing)
		{
			m_HasPreviousBallPosition = false;
			return;
		}

		BallController ball = matchManager.MatchBall;
		if (ball == null)
		{
			if (m_TrackedBall == null)
			{
				m_TrackedBall = FindFirstObjectByType<BallController>();
			}
			ball = m_TrackedBall;
		}

		if (ball == null || !ball.IsSpawned || !ball.IsServer || ball.IsMatchPaused)
		{
			m_HasPreviousBallPosition = false;
			return;
		}

		Vector3 currentBallPosition = ball.transform.position;
		if (!m_HasPreviousBallPosition || m_TrackedBall != ball)
		{
			m_TrackedBall = ball;
			m_PreviousBallPosition = currentBallPosition;
			m_HasPreviousBallPosition = true;
			return;
		}

		Vector3 delta = currentBallPosition - m_PreviousBallPosition;
		float distSqr = delta.sqrMagnitude;
		if (distSqr > 0.000001f && distSqr <= m_MaxSweepStepDistanceSqr)
		{
			float dist = Mathf.Sqrt(distSqr);
			Ray sweepRay = new Ray(m_PreviousBallPosition, delta / dist);
			// 薄い板トリガーを高速シュートが1ステップですり抜けるのを防ぐため、移動線分との交差を補完判定します。
			if (m_AreaCollider.Raycast(sweepRay, out _, dist))
			{
				m_PreviousBallPosition = currentBallPosition;
				BallEntered?.Invoke(ball);
				return;
			}
		}

		m_PreviousBallPosition = currentBallPosition;
	}

	private void OnTriggerEnter(Collider other)
	{
		// 無効なMonoBehaviourにも物理通知が届く場合があるため、明示的に除外します。
		if (!isActiveAndEnabled)
		{
			return;
		}

		BallController ball = other.GetComponentInParent<BallController>();
		if (ball == null || !ball.IsSpawned || !ball.IsServer || !ball.IsCatchCollider(other))
		{
			return;
		}

		BallEntered?.Invoke(ball);
	}
}
