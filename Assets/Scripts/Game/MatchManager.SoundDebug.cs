using System.Collections.Generic;
using System.Text;
using SoundSystem;
using Unity.Netcode;
using UnityEngine;

public partial class MatchManager
{
	private readonly List<AudioSource> m_DebugSources = new List<AudioSource>();
	private readonly StringBuilder m_AudioReport = new StringBuilder();
	private readonly Queue<string> m_EarHistory = new Queue<string>(8);

	private void RecordMissingCue(EGameSound cue) => RecordCue(cue.ToString(), false);
	private void RecordStartedCue(SoundData data, AudioClip clip, float gain) => RecordCue($"{data.name} / {clip.name} ×{gain:F2}", true);

	private void RecordCue(string cue, bool played)
	{
		if (m_EarHistory.Count >= 8) m_EarHistory.Dequeue();
		m_EarHistory.Enqueue($"{Time.unscaledTime:F1} 秒  {cue}  {(played ? "再生開始" : "未再生")}");
	}

	private ulong m_RequestedEar;
	private double m_LastEarRequest = -10d;
	private double m_LastEarReport = -10d;
	private string m_EarReport;

	/// <summary>ホストのデバッガーが選んだ端末にだけ、最大毎秒4回、その端末の再生状態を問い合わせます。</summary>
	public string InspectPlayerAudio(ulong id)
	{
		if (!Debug.isDebugBuild || !IsSpawned || !IsServer) return "ホストの開発環境で利用できます。";
		double now = Time.realtimeSinceStartupAsDouble;
		if (m_RequestedEar != id || now - m_LastEarRequest >= 0.25)
		{
			if (m_RequestedEar != id) m_LastEarReport = -10d;
			m_RequestedEar = id;
			m_LastEarRequest = now;
			RequestEarRpc(RpcTarget.Single(id, RpcTargetUse.Temp));
		}
		return now - m_LastEarReport < 2.0 ? m_EarReport : "端末の応答待ち (EditorまたはDevelopment Build)";
	}

	[Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
	private void RequestEarRpc(RpcParams rpcParams = default)
	{
		if (!Debug.isDebugBuild) return;
		var manager = SoundManager.Instance;
		m_AudioReport.Clear();
		AudioListener ear = null;
		foreach (AudioListener candidate in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
		{
			if (candidate.isActiveAndEnabled) { ear = candidate; break; }
		}
		m_AudioReport.AppendLine(ear != null ? $"Listener  {ear.name}" : "有効なListenerなし");
		if (manager != null)
		{
			manager.GetComponentsInChildren<AudioSource>(m_DebugSources);
			foreach (var source in m_DebugSources)
			{
				if (!source.isPlaying || source.clip == null || m_AudioReport.Length > 2500) continue;
				float distance = ear != null ? Vector3.Distance(ear.transform.position, source.transform.position) : 0f;
				if (!manager.TryInspect(source, out _, out _, out var handle)) continue;
				float boost = source.TryGetComponent(out SoundClipGainFilter filter) ? filter.Gain : 1f;
				float gain = boost * EstimateGain(source, distance) * AudioListener.volume;
				if (ear == null || source.mute || source.isVirtual || AudioListener.pause) gain = 0f;
				m_AudioReport.AppendLine($"{source.clip.name}   素材 ×{manager.GetClipGain(handle):F2}   推定 {gain:P0}   距離 {distance:F1} m");
			}
		}
		if (m_EarHistory.Count > 0)
		{
			m_AudioReport.AppendLine("最近のアクション");
			foreach (string entry in m_EarHistory) m_AudioReport.AppendLine(entry);
		}
		ReportEarRpc(m_AudioReport.ToString());
	}

	private static float EstimateGain(AudioSource source, float distance)
	{
		float d = Mathf.Clamp(distance, source.minDistance, source.maxDistance);
		float attenuation;
		switch (source.rolloffMode)
		{
			case AudioRolloffMode.Custom:
				attenuation = source.GetCustomCurve(AudioSourceCurveType.CustomRolloff).Evaluate(d / Mathf.Max(0.001f, source.maxDistance));
				break;
			case AudioRolloffMode.Linear:
				attenuation = 1f - Mathf.InverseLerp(source.minDistance, source.maxDistance, d);
				break;
			default:
				attenuation = source.minDistance / Mathf.Max(0.001f, d);
				break;
		}
		return source.volume * Mathf.Lerp(1f, attenuation, source.spatialBlend);
	}

	[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
	private void ReportEarRpc(string report, RpcParams rpcParams = default)
	{
		if (!Debug.isDebugBuild || rpcParams.Receive.SenderClientId != m_RequestedEar ||
			Time.realtimeSinceStartupAsDouble - m_LastEarRequest > 2d || report == null || report.Length > 4096) return;
		m_EarReport = report;
		m_LastEarReport = Time.realtimeSinceStartupAsDouble;
	}
}
