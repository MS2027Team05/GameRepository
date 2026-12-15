using System;
using UnityEngine;

/// <summary>
/// 投球の同期時刻とAnimatorの実際の再生位置を計測します。
/// </summary>
public sealed partial class PlayerAnimationController
{
	private bool m_TraceThrowActive;
	private uint m_TraceThrowVersion;
	private bool m_TraceClockMarker;
	private bool m_TraceAnimatorMarker;

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void ResetThrowTimingTrace()
	{
		m_TraceThrowActive = false;
		m_TraceClockMarker = false;
		m_TraceAnimatorMarker = false;
	}

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void TraceThrowState(EPlayerAnimationChannel channel, PlayerAnimationState state)
	{
		if (!IsSpawned || channel != EPlayerAnimationChannel.Throw)
		{
			return;
		}

		if (state.m_Animation != EPlayerAnimation.ThrowPlay)
		{
			if (m_TraceThrowActive)
			{
				ThrowTimingDiagnostics.Log(this, "ThrowStateEnded", $"version={m_TraceThrowVersion} next={state.m_Animation}");
			}
			ResetThrowTimingTrace();
			return;
		}

		if (m_TraceThrowActive && m_TraceThrowVersion == state.m_Version)
		{
			return;
		}

		m_TraceThrowActive = true;
		m_TraceThrowVersion = state.m_Version;
		m_TraceClockMarker = false;
		m_TraceAnimatorMarker = false;
		PlayerAnimationDefinition definition = Definition(EPlayerAnimation.ThrowPlay);
		ThrowTimingDiagnostics.Log(this, "ThrowStateApplied", FormattableString.Invariant($"version={state.m_Version} startedServerMs={state.m_StartedAt * 1000d:F3} notifyMs={(definition?.NotifyDelay ?? 0f) * 1000d:F3} durationMs={(definition?.Duration ?? 0f) * 1000d:F3} notifyFrame={definition?.NotifyFrame ?? 0}"));
	}

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void TraceOwnerThrowMarker(PlayerAnimationState state, PlayerAnimationDefinition definition)
	{
		ThrowTimingDiagnostics.Log(this, "OwnerMarkerSampled", FormattableString.Invariant($"version={state.m_Version} elapsedMs={state.Elapsed(AnimationTime) * 1000d:F3} markerServerMs={(state.m_StartedAt + definition.NotifyDelay) * 1000d:F3}"));
	}

	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	private void TraceThrowFrame()
	{
		if (!IsSpawned || !m_TraceThrowActive || (m_TraceClockMarker && m_TraceAnimatorMarker))
		{
			return;
		}

		PlayerAnimationState state = State(EPlayerAnimationChannel.Throw);
		if (state.m_Animation != EPlayerAnimation.ThrowPlay || state.m_Version != m_TraceThrowVersion)
		{
			ResetThrowTimingTrace();
			return;
		}

		PlayerAnimationDefinition definition = Definition(EPlayerAnimation.ThrowPlay);
		if (definition == null || definition.NotifyFrame <= 0 || definition.Duration <= 0f)
		{
			return;
		}

		double elapsed = state.Elapsed(AnimationTime);
		if (!m_TraceClockMarker && elapsed >= definition.NotifyDelay)
		{
			m_TraceClockMarker = true;
			ThrowTimingDiagnostics.Log(this, "ClockMarkerObserved", FormattableString.Invariant($"version={state.m_Version} elapsedMs={elapsed * 1000d:F3} markerServerMs={(state.m_StartedAt + definition.NotifyDelay) * 1000d:F3}"));
		}

		if (m_TraceAnimatorMarker)
		{
			return;
		}

		Animator actor = GetActivePlayerAnimator();
		if (actor == null || string.IsNullOrEmpty(definition.BodyState))
		{
			return;
		}

		int layer = actor.GetLayerIndex("Throw Layer");
		if (layer < 0)
		{
			return;
		}

		AnimatorStateInfo info = actor.GetCurrentAnimatorStateInfo(layer);
		float marker = definition.NotifyDelay / definition.Duration;
		if (info.fullPathHash == Animator.StringToHash(definition.BodyState) && info.normalizedTime >= marker && actor.GetLayerWeight(layer) > 0f)
		{
			m_TraceAnimatorMarker = true;
			ThrowTimingDiagnostics.Log(this, "AnimatorMarkerObserved", FormattableString.Invariant($"version={state.m_Version} normalized={info.normalizedTime:F4} markerNormalized={marker:F4} elapsedMs={elapsed * 1000d:F3}"));
		}
	}
}
