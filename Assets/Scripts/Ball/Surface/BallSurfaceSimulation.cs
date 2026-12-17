using UnityEngine;

/// <summary>
/// BallSurface上でのボール移動をTriangle単位で計算するSurface Physics本体です。
/// </summary>
/// <remarks>
/// 主な処理の流れ:
/// 1. 接触Triangle・SurfacePoint・入射速度からSimulationを初期化します。
/// 2. 速度をSurface接線方向とSurface法線方向へ分離して保持します。
/// 3. 各Physics Stepで法線方向のHeight運動とSurface方向の移動を進めます。
/// 4. Triangle境界へ到達するとEdge種別に応じたpartial処理へ遷移します。
/// 5. Flat・Smoothは隣Triangleへ連続移動し、ConvexはEdge回り込み、
///    Concaveは内角遷移、Vertexは球面パッチとして処理します。
/// 6. Ball本体のWorld中心とWorld速度はWorldStateを共通基準として維持します。
/// 7. 接地・バウンド時はSurface Physics専用の速度保持率と上限値を適用します。
///
/// Rigidbodyを直接操作するクラスではありません。
/// 計算結果のWorld位置・速度はBallPhysicsController.Surface.csがUnity側へ反映します。
/// </remarks>
public sealed partial class BallSurfaceSimulation
{
	public enum EAdvanceResult
	{
		Moved,
		NotInitialized,
		ConcaveEdgeReached,
		BoundaryEdgeReached,
		UnsupportedEdgeReached,
		InvalidGeometry,
		TransitionLimitReached
	}

	/// <summary>
	/// Surface初期化の成功または失敗理由です。
	/// </summary>
	public enum EInitializeResult
	{
		Success,
		InvalidSurface,
		ContactTriangleNotFound,
		InvalidTriangle,
		InvalidInput,
		InvalidTriangleGeometry,
		PointOutsideTriangle,
		InvalidNormal,
		InvalidWorldState,
		InvalidPlacement
	}

	private const float m_BarycentricTolerance = 0.0001f;
	private const float m_EntryEdgeIgnoreFraction = 0.0001f;
	private const float m_MinimumCalculationValue = 0.000001f;
	private const float m_MinimumHeight = 0.0001f;
	private const int m_MaximumTriangleTransitionsPerStep = 128;
	private const int m_MaximumVerticalImpactsPerStep = 8;

	/// <summary>
	/// Height方向とSurface方向を同期して進める際の
	/// 1回あたりの最大時間です。
	/// </summary>
	/// <remarks>
	/// 通常のFixedUpdate全体を先にHeight更新してから
	/// Surface移動すると、バウンド中にSharp Edgeへ入った際、
	/// Edge計算が「フレーム終端のHeight」を使ってしまいます。
	///
	/// 空中時だけ短い内部Stepへ分割することで、
	/// Heightと角回りの円弧半径をほぼ同時刻として扱います。
	/// </remarks>
	private const float m_MaximumCoupledStepTime = 0.005f;

	/// <summary>
	/// Sharp Convex Edgeへ入った瞬間に残すWorld速度の割合です。
	/// </summary>
	/// <remarks>
	/// 円弧を回っている最中に毎Frame減速するのではなく、
	/// Convex Edgeへ入った瞬間に1回だけ適用します。
	///
	/// World速度全体へ同じ倍率を掛けるため、進行方向は変えず、
	/// 角へ入った瞬間の運動エネルギーだけを減らします。
	/// </remarks>
	private const float m_ConvexEdgeSpeedRetention = 0.65f;

	/// <summary>
	/// Sharp Convex Edgeの表示カーブを円弧からどれだけ潰すかを表します。
	/// </summary>
	/// <remarks>
	/// 1.0なら通常の円弧に近いBezierカーブです。
	/// 1.0より小さくすると角の中央がEdge側へ寄り、
	/// World上の軌道が短くなります。
	///
	/// 今回は0.70として、円弧の自然な入り方を残しつつ
	/// 中央だけ少し潰します。
	/// </remarks>
	private const float m_ConvexCurveFlatten = 0.70f;

	/// <summary>
	/// 2本のEdge Crossingを同時到達として扱う
	/// Crossing Fractionの許容差です。
	/// </summary>
	private const float m_VertexCrossingFractionTolerance = 0.001f;



	private BallSurfaceSource m_SurfaceSource;
	private BallSurfaceMeshData m_MeshData;

	private int m_CurrentTriangleIndex;

	// 1回のAdvanceで実際に支持・遷移に使用したTriangleを再利用可能なSetに保持します。
	private readonly System.Collections.Generic.HashSet<int> m_TraversalTriangles =
		new System.Collections.Generic.HashSet<int>();

	/// <summary>
	/// 今回のSurface移動が管理するTriangleか判定します。
	/// </summary>
	public bool IsTraversalTriangle(int triangleIndex)
	{
		return m_IsInitialized && triangleIndex >= 0 &&
			(triangleIndex == m_CurrentTriangleIndex || m_TraversalTriangles.Contains(triangleIndex));
	}

	/// <summary>
	/// 現在の支持面と実行中のEdge / Vertex遷移の構成面を記録します。
	/// </summary>
	private void RecordTraversalTriangles()
	{
		if (m_CurrentTriangleIndex >= 0)
		{
			m_TraversalTriangles.Add(m_CurrentTriangleIndex);
		}

		if (m_IsConvexEdgeTransition && m_ConvexTargetTriangleIndex >= 0)
		{
			m_TraversalTriangles.Add(m_ConvexTargetTriangleIndex);
		}

		// Vertex球面パッチを構成する実Convex Edgeの両面を含めます。
		if (!m_IsConvexVertexSpherePatch || m_ConvexVertexSphereIncidentEdges == null || m_MeshData == null)
		{
			return;
		}

		foreach (BallSurfaceMeshData.ConvexEdgeReference edge in m_ConvexVertexSphereIncidentEdges)
		{
			if (edge.TriangleIndex >= 0)
			{
				m_TraversalTriangles.Add(edge.TriangleIndex);
			}

			if (m_MeshData.TryGetNeighbor(edge.TriangleIndex, edge.EdgeIndex,
				out int neighborTriangleIndex, out _) && neighborTriangleIndex >= 0)
			{
				m_TraversalTriangles.Add(neighborTriangleIndex);
			}
		}
	}

	private Vector3 m_SurfacePoint;
	// 初期化の衝突とは別に、移動中の実際の接触を通知します。
	internal event System.Action<Vector3, float> ImpactOccurred;
	private Vector3 m_SurfaceVelocity;

	private float m_Height;
	private float m_VerticalVelocity;

	private bool m_IsInitialized;


	private int m_LastEdgeTriangleIndex;
	private int m_LastEdgeIndex;
	private Vector3 m_LastEdgePoint;
	private BallSurfaceMeshData.EEdgeType m_LastEdgeType;

	private float m_GravityAcceleration;
	private float m_BounceSpeedThreshold;
	private float m_BounceNormalRetention;
	private float m_BounceTangentialRetention;
	private float m_MinBounceNormalSpeed;
	private float m_MaxBounceNormalSpeed;
	private float m_MaxBounceTangentialSpeed;
	private float m_GroundedDeceleration;
	private float m_GroundedStopSpeedThreshold;
	private float m_BallRadius;

	/// <summary>
	/// Sharp Convex Edgeを回り込んでいる途中かどうかです。
	/// </summary>
	private bool m_IsConvexEdgeTransition;

	private int m_ConvexTargetTriangleIndex;
	private int m_ConvexTargetEdgeIndex;

	private Vector3 m_ConvexEdgeDirection;
	private Vector3 m_ConvexEdgeStartPoint;
	private Vector3 m_ConvexEdgeEndPoint;
	private Vector3 m_ConvexSourceNormal;
	private Vector3 m_ConvexTargetNormal;

	private float m_ConvexSignedAngle;
	private float m_ConvexCurrentAngle;

	private float m_ConvexAlongSpeed;
	private float m_ConvexCrossSpeed;

	public bool IsInitialized
	{
		get
		{
			return m_IsInitialized;
		}
	}

	public BallSurfaceSource SurfaceSource
	{
		get
		{
			return m_SurfaceSource;
		}
	}

	public int CurrentTriangleIndex
	{
		get
		{
			return m_CurrentTriangleIndex;
		}
	}

	public Vector3 SurfacePoint
	{
		get
		{
			return m_SurfacePoint;
		}
	}

	public Vector3 SurfaceVelocity
	{
		get
		{
			return m_SurfaceVelocity;
		}
	}

	public float SurfaceSpeed
	{
		get
		{
			return m_SurfaceVelocity.magnitude;
		}
	}

	public float Height
	{
		get
		{
			return m_Height;
		}
	}

	public float VerticalVelocity
	{
		get
		{
			return m_VerticalVelocity;
		}
	}

	public bool IsGrounded
	{
		get
		{
			return !m_IsConcaveAirborneTransfer &&
				m_Height <=
					m_MinimumHeight &&
				m_VerticalVelocity <=
					0.0f;
		}
	}

	public bool HasLastEdge
	{
		get
		{
			return m_LastEdgeIndex >=
				0;
		}
	}

	public BallSurfaceMeshData.EEdgeType LastEdgeType
	{
		get
		{
			return m_LastEdgeType;
		}
	}

	public Vector3 LastEdgePoint
	{
		get
		{
			return m_LastEdgePoint;
		}
	}

	public int LastEdgeTriangleIndex
	{
		get
		{
			return m_LastEdgeTriangleIndex;
		}
	}

	public int LastEdgeIndex
	{
		get
		{
			return m_LastEdgeIndex;
		}
	}

	public BallSurfaceSimulation()
	{
		Reset();
	}

	/// <summary>
	/// Surface Physicsのパラメータを設定します。
	/// </summary>
	public void ConfigurePhysics(
		float gravityAcceleration,
		float bounceSpeedThreshold,
		float bounceNormalRetention,
		float bounceTangentialRetention,
		float minBounceNormalSpeed,
		float maxBounceNormalSpeed,
		float maxBounceTangentialSpeed,
		float groundedDeceleration,
		float groundedStopSpeedThreshold,
		float ballRadius)
	{
		m_GravityAcceleration =
			Mathf.Max(
				0.0f,
				gravityAcceleration);

		m_BounceSpeedThreshold =
			Mathf.Max(
				0.0f,
				bounceSpeedThreshold);

		m_BounceNormalRetention =
			Mathf.Clamp01(
				bounceNormalRetention);

		m_BounceTangentialRetention =
			Mathf.Clamp01(
				bounceTangentialRetention);

		m_MinBounceNormalSpeed =
			Mathf.Max(
				0.0f,
				minBounceNormalSpeed);

		m_MaxBounceNormalSpeed =
			Mathf.Max(
				0.0f,
				maxBounceNormalSpeed);

		m_MaxBounceTangentialSpeed =
			Mathf.Max(
				0.0f,
				maxBounceTangentialSpeed);

		m_GroundedDeceleration =
			Mathf.Max(
				0.0f,
				groundedDeceleration);

		m_GroundedStopSpeedThreshold =
			Mathf.Max(
				0.0f,
				groundedStopSpeedThreshold);

		m_BallRadius =
			Mathf.Max(
				0.0f,
				ballRadius);
	}

	/// <summary>
	/// Surface走行中のボール半径変化を追従します(Edge回り込み・Concave空中遷移中は次フレーム以降へ保留)。
	/// </summary>
	public bool UpdateBallRadius(
		float ballRadius)
	{
		if (!m_IsInitialized)
		{
			return false;
		}

		float clampedRadius =
			Mathf.Max(
				0.0f,
				ballRadius);

		if (Mathf.Approximately(
			m_BallRadius,
			clampedRadius))
		{
			return true;
		}

		if (m_IsConvexEdgeTransition ||
			m_IsConvexVertexSpherePatch ||
			m_IsConcaveAirborneTransfer)
		{
			return false;
		}

		if (!TryGetTriangleWorldData(
			m_CurrentTriangleIndex,
			out _,
			out _,
			out _,
			out Vector3 currentNormal))
		{
			return false;
		}

		m_BallRadius =
			clampedRadius;

		return TrySetWorldStateFromFacePoint(
			m_CurrentTriangleIndex,
			m_SurfacePoint,
			currentNormal);
	}


	// 直近の内部失敗を記録し、Advanceが失敗した場合だけ出力します。
	private string m_LastGeometryFailure;

	private bool RecordGeometryFailure(string reason,
		[System.Runtime.CompilerServices.CallerMemberName] string member = "",
		[System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
	{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
		m_LastGeometryFailure = $"Function={member} Line={line} Reason={reason}";
#endif
		return false;
	}

	private EAdvanceResult ReportInvalidGeometry(string reason,
		[System.Runtime.CompilerServices.CallerMemberName] string member = "",
		[System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
	{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
#if BALL_SURFACE_DIAGNOSTICS
		Debug.LogWarning($"[BallSurface][InvalidGeometry] Function={member} Line={line} Reason={reason} LastInnerFailure={m_LastGeometryFailure ?? "None"} Surface={m_SurfaceSource?.name} Triangle={m_CurrentTriangleIndex} LastEdgeTriangle={m_LastEdgeTriangleIndex} LastEdge={m_LastEdgeIndex} LastEdgeType={m_LastEdgeType} Convex={m_IsConvexEdgeTransition} Vertex={m_IsConvexVertexSpherePatch} Concave={m_IsConcaveAirborneTransfer} ConvexTarget={m_ConvexTargetTriangleIndex} SurfacePoint={m_SurfacePoint.ToString("F6")} WorldCenter={m_WorldCenter.ToString("F6")} WorldVelocity={m_WorldVelocity.ToString("F6")} Height={m_Height:F6} VerticalVelocity={m_VerticalVelocity:F6} Radius={m_BallRadius:F6} ConvexAngle={m_ConvexCurrentAngle:F6} ConvexSignedAngle={m_ConvexSignedAngle:F6} ConvexCrossSpeed={m_ConvexCrossSpeed:F6}");
#else
		Debug.LogWarning($"[BallSurface][InvalidGeometry] Function={member} Line={line} Reason={reason} LastInnerFailure={m_LastGeometryFailure ?? "None"} Triangle={m_CurrentTriangleIndex}");
#endif
#endif
		return EAdvanceResult.InvalidGeometry;
	}

	/// <summary>
	/// Surface Physicsを1Physics Step進めます。
	/// </summary>
	public EAdvanceResult Advance(
		float deltaTime)
	{
		ClearLastEdge();
		m_LastGeometryFailure = null;
		m_TraversalTriangles.Clear();

		if (!m_IsInitialized ||
			m_SurfaceSource == null ||
			m_MeshData == null)
		{
			return EAdvanceResult.NotInitialized;
		}

		RecordTraversalTriangles();

		if (deltaTime <=
			0.0f)
		{
			return EAdvanceResult.Moved;
		}

		float remainingTime =
			deltaTime;

		while (remainingTime >
			m_MinimumCalculationValue)
		{
			// 空中でConcaveへ入った場合だけ、
			// 通常のHeight / Surface進行から完全に分離します。
			if (m_IsConcaveAirborneTransfer)
			{
				float concaveStepTime =
					Mathf.Min(
						remainingTime,
						m_MaximumCoupledStepTime);

				EAdvanceResult concaveResult =
					AdvanceConcaveAirborneTransfer(
						concaveStepTime,
						out float unusedConcaveTime);

				RecordTraversalTriangles();

				if (concaveResult !=
					EAdvanceResult.Moved)
				{
					return concaveResult;
				}

				float consumedConcaveTime =
					Mathf.Clamp(
						concaveStepTime -
							unusedConcaveTime,
						0.0f,
						concaveStepTime);

				remainingTime -=
					consumedConcaveTime;

				// Concaveから別Traversalへ切り替わった場合は、
				// 未消費時間を新Traversalで続けて処理します。
				if (unusedConcaveTime >
					m_MinimumCalculationValue)
				{
					continue;
				}

				continue;
			}

			bool requiresCoupledStep =
				m_Height >
					m_MinimumHeight ||
				Mathf.Abs(
					m_VerticalVelocity) >
					m_MinimumCalculationValue ||
				m_IsConvexEdgeTransition ||
				m_IsConvexVertexSpherePatch;

			float stepTime =
				requiresCoupledStep
					? Mathf.Min(
						remainingTime,
						m_MaximumCoupledStepTime)
					: remainingTime;

			AdvanceVerticalMotion(
				stepTime);

			if (IsGrounded &&
				!m_IsConvexEdgeTransition &&
				!m_IsConvexVertexSpherePatch)
			{
				ApplyGroundedDeceleration(
					stepTime);
			}

			EAdvanceResult surfaceResult =
				AdvanceSurfaceMotion(
					stepTime);

			RecordTraversalTriangles();

			if (!RefreshWorldStateFromCurrentTraversal())
			{
				return ReportInvalidGeometry("RefreshWorldStateFromCurrentTraversal");
			}

			if (surfaceResult !=
				EAdvanceResult.Moved)
			{
				return surfaceResult;
			}

			remainingTime -=
				stepTime;
		}

		return EAdvanceResult.Moved;
	}

	/// <summary>
	/// Surface法線方向の運動を更新します。
	/// </summary>
	/// <remarks>
	/// Height = h0 + v0*t - 0.5*g*t^2
	/// の着地時刻を求めることで、
	/// FixedUpdate途中に着地しても残り時間で
	/// すぐ次のバウンドへ移行します。
	/// </remarks>
	private void AdvanceVerticalMotion(
		float deltaTime)
	{
		float remainingTime =
			deltaTime;

		int impactCount =
			0;

		while (remainingTime >
			m_MinimumCalculationValue)
		{
			if (m_Height <=
					m_MinimumHeight &&
				m_VerticalVelocity <=
					0.0f)
			{
				m_Height =
					0.0f;

				m_VerticalVelocity =
					0.0f;

				return;
			}

			if (impactCount >=
				m_MaximumVerticalImpactsPerStep)
			{
				// 極端に短い周期のバウンドが1Step内で
				// 繰り返される場合は安定側へ倒します。
				m_Height =
					0.0f;

				m_VerticalVelocity =
					0.0f;

				return;
			}

			if (!TryCalculateSurfaceHitTime(
				remainingTime,
				out float hitTime))
			{
				IntegrateVerticalMotion(
					remainingTime);

				return;
			}

			// 着地する瞬間まで正確に進めます。
			IntegrateVerticalMotion(
				hitTime);

			m_Height =
				0.0f;

			float impactSpeed =
				Mathf.Max(
					0.0f,
					-m_VerticalVelocity);

			m_VerticalVelocity =
				0.0f;


			if (ImpactOccurred != null)
			{
				Vector3 soundPosition = TryGetCurrentSurfaceNormal(out Vector3 normal)
					? m_SurfacePoint + normal * m_BallRadius : m_WorldCenter;
				ImpactOccurred.Invoke(soundPosition, impactSpeed);
			}
			bool bounced =
				HandleSurfaceImpact(
					impactSpeed);

			remainingTime -=
				hitTime;

			impactCount++;

			if (!bounced)
			{
				return;
			}
		}
	}

	/// <summary>
	/// 現在のHeight / VerticalVelocityから、
	/// 指定時間内にSurfaceへ到達する時刻を求めます。
	/// </summary>
	private bool TryCalculateSurfaceHitTime(
		float maximumTime,
		out float hitTime)
	{
		hitTime =
			0.0f;

		if (maximumTime <=
			0.0f)
		{
			return false;
		}

		if (m_GravityAcceleration <=
			m_MinimumCalculationValue)
		{
			if (m_VerticalVelocity >=
				-m_MinimumCalculationValue)
			{
				return false;
			}

			float linearHitTime =
				m_Height /
				-m_VerticalVelocity;

			if (linearHitTime <
					0.0f ||
				linearHitTime >
					maximumTime)
			{
				return false;
			}

			hitTime =
				linearHitTime;

			return true;
		}

		// h(t) = h0 + v0*t - 0.5*g*t^2 = 0
		//
		// 正の解:
		// t = (v0 + sqrt(v0^2 + 2*g*h0)) / g
		float discriminant =
			m_VerticalVelocity *
				m_VerticalVelocity +
			2.0f *
				m_GravityAcceleration *
				Mathf.Max(
					0.0f,
					m_Height);

		if (discriminant <
			0.0f)
		{
			return false;
		}

		float candidateTime =
			(
				m_VerticalVelocity +
				Mathf.Sqrt(
					discriminant)
			) /
			m_GravityAcceleration;

		// Height=0かつ上昇中なら、
		// candidateTimeは次の着地時刻になります。
		if (candidateTime <=
			m_MinimumCalculationValue)
		{
			return false;
		}

		if (candidateTime >
			maximumTime)
		{
			return false;
		}

		hitTime =
			candidateTime;

		return true;
	}

	/// <summary>
	/// 法線方向の等加速度運動を指定時間だけ進めます。
	/// </summary>
	private void IntegrateVerticalMotion(
		float deltaTime)
	{
		if (deltaTime <=
			0.0f)
		{
			return;
		}

		m_Height +=
			m_VerticalVelocity *
				deltaTime -
			0.5f *
				m_GravityAcceleration *
				deltaTime *
				deltaTime;

		m_VerticalVelocity -=
			m_GravityAcceleration *
				deltaTime;

		if (m_Height <
			0.0f)
		{
			m_Height =
				0.0f;
		}
	}

	/// <summary>
	/// Surfaceへ衝突した際のバウンドを処理します。
	/// </summary>
	/// <returns>
	/// 再バウンドした場合はtrueです。
	/// </returns>
	private bool HandleSurfaceImpact(
		float impactSpeed)
	{
		ApplySurfaceSpeedScale(
			m_BounceTangentialRetention);

		ClampSurfaceSpeed(
			m_MaxBounceTangentialSpeed);

		if (impactSpeed <
			m_BounceSpeedThreshold)
		{
			m_VerticalVelocity =
				0.0f;

			return false;
		}

		float bounceSpeed =
			impactSpeed *
				m_BounceNormalRetention;

		if (m_MinBounceNormalSpeed >
			0.0f)
		{
			bounceSpeed =
				Mathf.Max(
					bounceSpeed,
					m_MinBounceNormalSpeed);
		}

		if (m_MaxBounceNormalSpeed >
			0.0f)
		{
			bounceSpeed =
				Mathf.Min(
					bounceSpeed,
					m_MaxBounceNormalSpeed);
		}

		if (bounceSpeed <=
			m_MinimumCalculationValue)
		{
			m_VerticalVelocity =
				0.0f;

			return false;
		}

		m_VerticalVelocity =
			bounceSpeed;


		return true;
	}

	/// <summary>
	/// 接地中のSurface方向速度を減速します。
	/// </summary>
	private void ApplyGroundedDeceleration(
		float deltaTime)
	{
		float currentSpeed =
			m_SurfaceVelocity.magnitude;

		if (currentSpeed <=
			m_GroundedStopSpeedThreshold)
		{
			m_SurfaceVelocity =
				Vector3.zero;

			return;
		}

		if (m_GroundedDeceleration <=
			0.0f)
		{
			return;
		}

		float nextSpeed =
			Mathf.MoveTowards(
				currentSpeed,
				0.0f,
				m_GroundedDeceleration *
					deltaTime);

		if (nextSpeed <=
			m_GroundedStopSpeedThreshold)
		{
			m_SurfaceVelocity =
				Vector3.zero;

			return;
		}

		m_SurfaceVelocity =
			m_SurfaceVelocity.normalized *
				nextSpeed;
	}

	/// <summary>
	/// Surface方向速度を指定された最大速度へ制限します。
	/// </summary>
	/// <remarks>
	/// Sharp Convex Edge遷移中も同じ倍率を適用するため、
	/// ApplySurfaceSpeedScale経由で速度を制限します。
	/// </remarks>
	private void ClampSurfaceSpeed(
		float maximumSpeed)
	{
		float clampedMaximumSpeed =
			Mathf.Max(
				0.0f,
				maximumSpeed);

		if (clampedMaximumSpeed <=
			0.0f)
		{
			return;
		}

		float currentSpeed =
			m_SurfaceVelocity.magnitude;

		if (currentSpeed <=
				clampedMaximumSpeed ||
			currentSpeed <=
				m_MinimumCalculationValue)
		{
			return;
		}

		ApplySurfaceSpeedScale(
			clampedMaximumSpeed /
				currentSpeed);
	}

	/// <summary>
	/// Surface方向速度へ一様な倍率を適用します。
	/// </summary>
	private void ApplySurfaceSpeedScale(
		float scale)
	{
		float clampedScale =
			Mathf.Max(
				0.0f,
				scale);

		m_SurfaceVelocity *=
			clampedScale;

		if (m_IsConvexEdgeTransition)
		{
			m_ConvexAlongSpeed *=
				clampedScale;

			m_ConvexCrossSpeed *=
				clampedScale;
		}

	}

	/// <summary>
	/// 現在のSurfacePointからBall中心までのWorld Offsetを取得します。
	/// </summary>
	/// <remarks>
	/// Flat / Smooth Edgeでは従来通り、
	///
	/// SurfaceNormal * (BallRadius + Height)
	///
	/// を返します。
	///
	/// Sharp Convex EdgeではEdge用Offsetを返し、
	/// Convex VertexではVertex中心の球面パッチ上のOffsetを返します。
	/// 球面パッチはSurface速度から回転角を求めるため、
	/// Vertex補間による追加移動を発生させません。
	/// </remarks>
	public bool TryGetCurrentBallCenterOffset(
		out Vector3 ballCenterOffset)
	{
		ballCenterOffset =
			Vector3.zero;

		if (!m_IsInitialized ||
			!m_HasWorldState)
		{
			return false;
		}

		ballCenterOffset =
			m_WorldCenter -
			m_SurfacePoint;

		return true;
	}

	/// <summary>
	/// 3次Bezierカーブ上の位置を取得します。
	/// </summary>
	private Vector3 EvaluateCubicBezier(
		Vector3 point0,
		Vector3 point1,
		Vector3 point2,
		Vector3 point3,
		float progress)
	{
		float clampedProgress =
			Mathf.Clamp01(
				progress);

		float inverseProgress =
			1.0f -
			clampedProgress;

		float inverseProgressSquared =
			inverseProgress *
			inverseProgress;

		float progressSquared =
			clampedProgress *
			clampedProgress;

		return
			point0 *
				inverseProgressSquared *
				inverseProgress +
			3.0f *
				point1 *
				inverseProgressSquared *
				clampedProgress +
			3.0f *
				point2 *
				inverseProgress *
				progressSquared +
			point3 *
				progressSquared *
				clampedProgress;
	}

	/// <summary>
	/// 現在位置で使用する連続したSurface Normalを取得します。
	/// </summary>
	public bool TryGetCurrentSurfaceNormal(
		out Vector3 surfaceNormal)
	{
		surfaceNormal =
			Vector3.zero;

		if (!m_IsInitialized)
		{
			return false;
		}

		if (m_IsConcaveAirborneTransfer)
		{
			surfaceNormal =
				m_ConcaveReferenceNormal;

			return surfaceNormal.sqrMagnitude >
				m_MinimumCalculationValue *
					m_MinimumCalculationValue;
		}


		if (m_IsConvexVertexSpherePatch)
		{
			surfaceNormal =
				m_ConvexVertexSphereRadialDirection;

			return surfaceNormal.sqrMagnitude >
				m_MinimumCalculationValue *
					m_MinimumCalculationValue;
		}

		if (m_IsConvexEdgeTransition)
		{
			surfaceNormal =
				GetConvexTransitionNormal();

			return surfaceNormal.sqrMagnitude >
				m_MinimumCalculationValue *
					m_MinimumCalculationValue;
		}

		return TryGetSmoothWorldNormal(
			m_CurrentTriangleIndex,
			m_SurfacePoint,
			out surfaceNormal);
	}

	public void Reset()
	{
		m_TraversalTriangles.Clear();

		m_SurfaceSource =
			null;

		m_MeshData =
			null;

		m_CurrentTriangleIndex =
			-1;

		m_SurfacePoint =
			Vector3.zero;

		m_SurfaceVelocity =
			Vector3.zero;

		m_Height =
			0.0f;

		m_VerticalVelocity =
			0.0f;

		m_IsInitialized =
			false;

		ResetConcaveAirborneTransfer();

		ResetConvexEdgeTransition();

		ResetConvexVertexSpherePatch();

		ResetWorldState();

		ClearLastEdge();
	}

	/// <summary>
	/// TriangleのWorld頂点と幾何法線を取得します。
	/// </summary>
	private bool TryGetTriangleWorldData(
		int triangleIndex,
		out Vector3 vertexA,
		out Vector3 vertexB,
		out Vector3 vertexC,
		out Vector3 surfaceNormal)
	{
		vertexA =
			Vector3.zero;

		vertexB =
			Vector3.zero;

		vertexC =
			Vector3.zero;

		surfaceNormal =
			Vector3.zero;

		if (m_SurfaceSource == null ||
			m_MeshData == null ||
			triangleIndex < 0 ||
			triangleIndex >=
				m_MeshData.TriangleCount)
		{
			return false;
		}

		m_MeshData.GetTriangleLocalVertices(
			triangleIndex,
			out Vector3 localVertexA,
			out Vector3 localVertexB,
			out Vector3 localVertexC);

		Transform surfaceTransform =
			m_SurfaceSource.transform;

		vertexA =
			surfaceTransform.TransformPoint(
				localVertexA);

		vertexB =
			surfaceTransform.TransformPoint(
				localVertexB);

		vertexC =
			surfaceTransform.TransformPoint(
				localVertexC);

		Vector3 edgeAB =
			vertexB -
				vertexA;

		Vector3 edgeAC =
			vertexC -
				vertexA;

		Vector3 normal =
			Vector3.Cross(
				edgeAB,
				edgeAC);

		if (normal.sqrMagnitude <=
			m_MinimumCalculationValue *
				m_MinimumCalculationValue)
		{
			return false;
		}

		surfaceNormal =
			normal.normalized;

		return true;
	}

	private Vector3 ProjectPointToPlane(
		Vector3 point,
		Vector3 planePoint,
		Vector3 planeNormal)
	{
		float distance =
			Vector3.Dot(
				point -
					planePoint,
				planeNormal);

		return point -
			planeNormal *
				distance;
	}

	private bool TryCalculateBarycentric(
		Vector3 point,
		Vector3 vertexA,
		Vector3 vertexB,
		Vector3 vertexC,
		out Vector3 barycentric)
	{
		barycentric =
			Vector3.zero;

		Vector3 vector0 =
			vertexB -
				vertexA;

		Vector3 vector1 =
			vertexC -
				vertexA;

		Vector3 vector2 =
			point -
				vertexA;

		float dot00 =
			Vector3.Dot(
				vector0,
				vector0);

		float dot01 =
			Vector3.Dot(
				vector0,
				vector1);

		float dot11 =
			Vector3.Dot(
				vector1,
				vector1);

		float dot20 =
			Vector3.Dot(
				vector2,
				vector0);

		float dot21 =
			Vector3.Dot(
				vector2,
				vector1);

		float denominator =
			dot00 *
				dot11 -
			dot01 *
				dot01;

		if (Mathf.Abs(
			denominator) <=
			m_MinimumCalculationValue)
		{
			return false;
		}

		float inverseDenominator =
			1.0f /
				denominator;

		float coordinateB =
			(
				dot11 *
					dot20 -
				dot01 *
					dot21
			) *
			inverseDenominator;

		float coordinateC =
			(
				dot00 *
					dot21 -
				dot01 *
					dot20
			) *
			inverseDenominator;

		float coordinateA =
			1.0f -
				coordinateB -
				coordinateC;

		barycentric =
			new Vector3(
				coordinateA,
				coordinateB,
				coordinateC);

		return true;
	}

	private bool IsInsideTriangle(
		Vector3 barycentric)
	{
		return barycentric.x >=
				-m_BarycentricTolerance &&
			barycentric.y >=
				-m_BarycentricTolerance &&
			barycentric.z >=
				-m_BarycentricTolerance;
	}


}
