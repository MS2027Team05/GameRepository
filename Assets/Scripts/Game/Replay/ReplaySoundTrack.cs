using System.Collections.Generic;
using SoundSystem;
using UnityEngine;

/// <summary>各端末で発音した試合の効果音を時刻・設定・座標とともに保持し、得点クリップへ切り出します。</summary>
public static class ReplaySoundTrack
{
	public struct Entry
	{
		public EGameSound m_Cue;
		internal SoundHandle m_LoopHandle;
		internal float m_EndTime;
		public float m_Time;
		public Vector3 m_Position;
		public SoundData m_Data;
		public AudioClip m_Clip;
		public float m_Pitch;
		public float m_ClipGain;
		public float m_VolumeScale;
		public bool m_Is2D;
	}

	private const int m_RecordLimit = 512;
	private static readonly Queue<Entry> m_Recent = new Queue<Entry>(m_RecordLimit);
	private static readonly Dictionary<SoundHandle, float> m_LoopEnds = new Dictionary<SoundHandle, float>();

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
	private static void Reset()
	{
		AudioSourcePool.VoiceReturned -= EndLoop;
		AudioSourcePool.VoiceReturned += EndLoop;
		Clear();
	}

	internal static void Clear()
	{
		m_Recent.Clear();
		m_LoopEnds.Clear();
	}

	internal static bool ShouldRecord(EGameSound cue, bool loop)
	{
		return cue != EGameSound.Goal && cue != EGameSound.MenuClick && cue != EGameSound.MenuMove &&
			(!loop || cue == EGameSound.ActionHold);
	}

	internal static void Record(EGameSound cue, SoundHandle handle, SoundData data, Vector3 position, AudioClip clip, float pitch, float clipGain, float volumeScale)
	{
		if (m_Recent.Count == m_RecordLimit)
		{
			var oldest = m_Recent.Dequeue();
			if (oldest.m_LoopHandle.IsValid) m_LoopEnds.Remove(oldest.m_LoopHandle);
		}
		if (data.Loop) m_LoopEnds[handle] = float.PositiveInfinity;
		m_Recent.Enqueue(new Entry { m_Cue = cue, m_LoopHandle = data.Loop ? handle : default, m_Time = Time.time, m_Data = data, m_Position = position, m_Clip = clip, m_Pitch = pitch, m_ClipGain = clipGain, m_VolumeScale = volumeScale, m_Is2D = data.Position == ESoundPosition.TwoDimensional });
	}

	private static void EndLoop(SoundHandle handle)
	{
		if (m_LoopEnds.TryGetValue(handle, out float endTime) && float.IsPositiveInfinity(endTime))
		{
			m_LoopEnds[handle] = Time.time;
		}
	}

	internal static void CopyInterval(float start, float duration, List<Entry> output)
	{
		output.Clear();
		foreach (Entry entry in m_Recent)
		{
			float time = entry.m_Time - start;
			Entry relative = entry;
			if (time > duration) continue;
			if (entry.m_LoopHandle.IsValid)
			{
				relative.m_EndTime = Mathf.Min(duration, m_LoopEnds[entry.m_LoopHandle] - start);
				if (relative.m_EndTime <= Mathf.Max(0f, time)) continue;
			}
			else if (time < 0f) continue;
			relative.m_Time = Mathf.Max(0f, time);
			output.Add(relative);
		}
	}
}
