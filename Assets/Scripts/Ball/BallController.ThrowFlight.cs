using UnityEngine;

/// <summary>
/// Clientで通常投球の手離れから最初の飛翔座標が届くまでの動きを補います。
/// VisualRootだけを動かし、ボール本体の座標、速度、衝突判定は変更しません。
/// </summary>
public partial class BallController
{
	private struct ThrowFlightVisual
	{
		public Vector3 m_Origin;
		public Vector3 m_Direction;
		public double m_StartedAt;
		public float m_FirstMovementTime;
	}

	private readonly BallFlightPrediction m_FlightPrediction = new BallFlightPrediction();
	private ThrowFlightVisual? m_ThrowFlight;
	private const float m_MaxMovementWait = 0.15f;
	private const float m_MaxBlendDuration = 0.45f;

	/// <summary>
	/// 通知姿勢と親子解除の両方が届いても、飛び始めの位置と時計は一度だけ設定します。
	/// </summary>
	private void BeginThrowFlightVisual(PlayerBallCarrier holder, Vector3 origin)
	{
		if (IsServer || m_ThrowFlight.HasValue || m_VisualRoot == null || IsMatchPaused ||
			holder.ThrowAnimation == null || holder.ThrowAnimation.ThrowVersion == m_ThrowVersionAtPickup ||
			!holder.TryTakeThrowAim(out Vector3 direction, out Vector3? target)) return;

		if (target.HasValue) direction = ResolveThrowDirection(origin, direction, target.Value);
		if (!TryGetRespawnSphere(out _, out float radius, out _)) radius = 0f;
		m_FlightPrediction.Build(m_BallPhysics, origin, direction, m_ShootPower, radius,
			m_MaxMovementWait + m_MaxBlendDuration);
		m_ThrowFlight = new ThrowFlightVisual
		{
			m_Origin = origin,
			m_Direction = direction,
			m_StartedAt = Time.timeAsDouble
		};
	}

	/// <summary>
	/// 手離れ直後は初速と減速量から表示位置を求めます。
	/// 本体が動き始めたら、待ち時間に応じて少しずつ同期座標の割合を増やします。
	/// </summary>
	private void UpdateThrowFlightVisual()
	{
		if (!m_ThrowFlight.HasValue) return;
		if (m_PullVisualState.Value.m_Phase != 0 || m_VisualRoot == null || m_VisualRoot.parent != transform)
		{
			// 奪取やキャッチの表示は既に別の処理が担当しています。
			m_ThrowFlight = null;
			return;
		}

		ThrowFlightVisual flight = m_ThrowFlight.Value;
		float elapsed = (float)(Time.timeAsDouble - flight.m_StartedAt);
		if (!IsSpawned || IsMatchPaused || (HasHolder ? !m_ReleaseVisualPose.HasValue : !IsShotInFlight))
		{
			EndThrowFlightVisual();
			return;
		}

		Vector3 actual = m_ReleaseVisualPose?.position ?? transform.TransformPoint(VisualDefaultLocalPosition);
		float travel = Vector3.Dot(actual - flight.m_Origin, flight.m_Direction);
		if (!HasHolder && transform.parent == null && travel > 0.01f &&
			flight.m_FirstMovementTime == 0f && elapsed <= m_MaxMovementWait)
		{
			flight.m_FirstMovementTime = elapsed;
		}

		float blend = 0f;
		if (flight.m_FirstMovementTime > 0f)
		{
			float duration = Mathf.Clamp(flight.m_FirstMovementTime * 4f, 0.16f, m_MaxBlendDuration);
			blend = Mathf.SmoothStep(0f, 1f, (elapsed - flight.m_FirstMovementTime) / duration);
		}
		else if (elapsed > m_MaxMovementWait)
		{
			// 所持解除や座標が途切れた場合は表示だけを飛ばし続けず、元の表示へ戻します。
			blend = Mathf.SmoothStep(0f, 1f, (elapsed - m_MaxMovementWait) / m_MaxMovementWait);
			elapsed = m_MaxMovementWait;
		}
		if (blend >= 1f)
		{
			EndThrowFlightVisual();
			return;
		}

		m_VisualRoot.position = m_FlightPrediction.Evaluate(elapsed, flight.m_FirstMovementTime, blend, actual);
		m_ThrowFlight = flight;
	}

	private void EndThrowFlightVisual()
	{
		if (!m_ThrowFlight.HasValue) return;
		m_ThrowFlight = null;
		if (m_VisualRoot != null && m_VisualRoot.parent == transform)
		{
			if (m_ReleaseVisualPose.HasValue) ApplyReleaseVisualPose();
			else m_VisualRoot.localPosition = VisualDefaultLocalPosition;
		}
	}
}
