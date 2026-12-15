using System;
using UnityEngine;

/// <summary>
/// 所持解除、描画の復元、ボール本体の移動開始を読み取り専用で計測します。
/// </summary>
public partial class BallController
{
	private const float m_TraceMotionDistanceSquared = 0.0001f;
	private const double m_TraceWatchSeconds = 1d;
	private bool m_TraceBallTracking;
	private bool m_TraceVisualAttached;
	private bool m_TraceReleaseSeen;
	private bool m_TraceRootBaselineSet;
	private bool m_TraceRootMoved;
	private bool m_TraceVisualMoved;
	private bool m_TraceVisualBaselineSet;
	private ulong m_TraceHolderObjectId;
	private Transform m_TraceLastParent;
	private Vector3 m_TracePreviousRoot;
	private Vector3 m_TraceRootBaseline;
	private Vector3 m_TraceVisualBaseline;
	private double m_TraceReleaseRealtime;

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void ResetBallTimingTrace()
	{
		m_TraceBallTracking = false;
		m_TraceVisualAttached = false;
		m_TraceReleaseSeen = false;
		m_TraceLastParent = null;
	}

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void TraceVisualAttached(PlayerBallCarrier holder)
	{
		if (!IsSpawned || holder == null || m_VisualRoot == null || m_VisualRoot.parent != holder.BallHoldPoint)
		{
			return;
		}

		if (m_TraceVisualAttached && m_TraceHolderObjectId == holder.NetworkObjectId)
		{
			return;
		}

		m_TraceBallTracking = true;
		m_TraceVisualAttached = true;
		m_TraceHolderObjectId = holder.NetworkObjectId;
		m_TraceReleaseSeen = false;
		m_TraceRootBaselineSet = false;
		m_TraceVisualBaselineSet = false;
		m_TraceRootMoved = false;
		m_TraceVisualMoved = false;
		m_TraceLastParent = transform.parent;
		m_TracePreviousRoot = transform.position;
		TraceBallSnapshot("VisualAttached");
	}

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void TraceHolderState(bool previousValue, bool newValue)
	{
		if (!IsSpawned)
		{
			return;
		}

		if (previousValue && !newValue)
		{
			BeginTraceRelease();
		}
		TraceBallSnapshot("HolderStateChanged", $"previous={previousValue} current={newValue} holderVar={m_CurrentHolderNetworkObjectId.Value}");
	}

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void TraceHolderObject(ulong previousValue, ulong newValue)
	{
		TraceBallSnapshot("HolderObjectChanged", $"previous={previousValue} current={newValue}");
	}

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void TraceHostShot(string phase)
	{
		if (HasHolder)
		{
			m_TraceHolderObjectId = m_CurrentHolderNetworkObjectId.Value;
		}
		TraceBallSnapshot(phase);
	}

	private void BeginTraceRelease()
	{
		if (!m_TraceBallTracking || m_TraceReleaseSeen)
		{
			return;
		}
		m_TraceReleaseSeen = true;
		m_TraceReleaseRealtime = Time.realtimeSinceStartupAsDouble;
	}

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void TraceVisualRestored()
	{
		if (!IsSpawned || !m_TraceVisualAttached || m_VisualRoot == null || m_VisualRoot.parent != transform)
		{
			return;
		}

		m_TraceVisualAttached = false;
		BeginTraceRelease();
		m_TraceVisualBaselineSet = true;
		m_TraceVisualBaseline = m_VisualRoot.position;
		TraceBallSnapshot("VisualRestored");
	}

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void TraceBallFrame()
	{
		if (!IsSpawned || !m_TraceBallTracking)
		{
			return;
		}

		Transform parent = transform.parent;
		Vector3 position = transform.position;
		if (parent != m_TraceLastParent)
		{
			if (parent == null)
			{
				BeginTraceRelease();
				TraceBallSnapshot("RootParentDetachedObserved", FormattableString.Invariant($"deltaFromLastSampleM={Vector3.Distance(position, m_TracePreviousRoot):F4}"));
			}
			else
			{
				TraceBallSnapshot("RootParentAttachedObserved");
			}
			m_TraceLastParent = parent;
		}

		if (m_TraceReleaseSeen && parent == null && !m_TraceRootBaselineSet)
		{
			m_TraceRootBaselineSet = true;
			m_TraceRootBaseline = position;
			TraceBallSnapshot("RootFirstUnparentedSample");
		}
		else if (m_TraceRootBaselineSet && !m_TraceRootMoved && parent == null &&
			(position - m_TraceRootBaseline).sqrMagnitude >= m_TraceMotionDistanceSquared)
		{
			m_TraceRootMoved = true;
			TraceBallSnapshot("RootMovementObserved", FormattableString.Invariant($"deltaM={Vector3.Distance(position, m_TraceRootBaseline):F4}"));
		}

		if (m_TraceVisualBaselineSet && !m_TraceVisualMoved && m_VisualRoot != null &&
			m_VisualRoot.parent == transform && (m_VisualRoot.position - m_TraceVisualBaseline).sqrMagnitude >= m_TraceMotionDistanceSquared)
		{
			m_TraceVisualMoved = true;
			TraceBallSnapshot("VisualMovementObserved", FormattableString.Invariant($"deltaM={Vector3.Distance(m_VisualRoot.position, m_TraceVisualBaseline):F4}"));
		}

		m_TracePreviousRoot = position;
		if (m_TraceReleaseSeen && m_TraceRootMoved && m_TraceVisualMoved && !HasHolder)
		{
			m_TraceBallTracking = false;
		}
		else if (m_TraceReleaseSeen && Time.realtimeSinceStartupAsDouble - m_TraceReleaseRealtime >= m_TraceWatchSeconds)
		{
			TraceBallSnapshot("MotionWatchEnded", $"rootMoved={m_TraceRootMoved} visualMoved={m_TraceVisualMoved}");
			m_TraceBallTracking = false;
		}
	}

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void TraceBallSnapshot(string phase, string extra = "")
	{
		if (!IsSpawned)
		{
			return;
		}
		string visual = m_VisualRoot != null ? m_VisualRoot.position.ToString("F4") : "none";
		string velocity = m_Rigidbody != null ? m_Rigidbody.linearVelocity.ToString("F4") : "none";
		ThrowTimingDiagnostics.Log(this, phase, $"holderObject={m_TraceHolderObjectId} hasHolder={HasHolder} rootParented={transform.parent != null} visualOnRoot={m_VisualRoot != null && m_VisualRoot.parent == transform} rootPos={transform.position.ToString("F4")} visualPos={visual} velocity={velocity} {extra}");
	}
}
