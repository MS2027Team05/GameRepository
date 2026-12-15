using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 投球の計測専用ログ。通信内容やゲーム状態には変更を加えません。
/// </summary>
internal static class ThrowTimingDiagnostics
{
	[System.Diagnostics.Conditional("UNITY_EDITOR")]
	[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
	internal static void Log(NetworkBehaviour source, string phase, string detail = "")
	{
		if (source == null || !source.IsSpawned || source.NetworkManager == null)
		{
			return;
		}

		NetworkManager manager = source.NetworkManager;
		string role = source.IsHost ? "Host" : source.IsServer ? "Server" : "Client";
		Debug.Log(FormattableString.Invariant($"[ThrowTiming] phase={phase} peer={manager.LocalClientId} role={role} object={source.NetworkObjectId} owner={source.OwnerClientId} isOwner={source.IsOwner} frame={Time.frameCount} realtimeMs={Time.realtimeSinceStartupAsDouble * 1000d:F3} serverMs={manager.ServerTime.Time * 1000d:F3} localMs={manager.LocalTime.Time * 1000d:F3} {detail}"), source);
	}
}
