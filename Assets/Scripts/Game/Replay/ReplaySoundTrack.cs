using System.Collections.Generic;
using SoundSystem;
using UnityEngine;

/// <summary>各端末で発音した試合の単発音を時刻・設定・座標とともに保持し、得点クリップへ切り出します。</summary>
public static class ReplaySoundTrack
{
	public struct Entry
	{
		public float m_Time;
		public Vector3 m_Position;
		public SoundData m_Data;
		public AudioClip m_Clip;
		public float m_Pitch;
		public float m_ClipGain;
		public float m_VolumeScale;
		public bool m_Is2D;
	}

	private static readonly Queue<Entry> m_Recent = new Queue<Entry>(512);

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
	private static void Reset() => m_Recent.Clear();

	internal static void Record(SoundData data, Vector3 position, AudioClip clip, float pitch, float clipGain, float volumeScale)
	{
		if (m_Recent.Count == 512) m_Recent.Dequeue();
		m_Recent.Enqueue(new Entry { m_Time = UnityEngine.Time.time, m_Data = data, m_Position = position, m_Clip = clip, m_Pitch = pitch, m_ClipGain = clipGain, m_VolumeScale = volumeScale, m_Is2D = data.Position == ESoundPosition.TwoDimensional });
	}

	internal static void CopyInterval(float start, float duration, List<Entry> output)
	{
		output.Clear();
		foreach (Entry entry in m_Recent)
		{
			float time = entry.m_Time - start;
			if (time < 0f || time > duration) continue;
			Entry relative = entry;
			relative.m_Time = time;
			output.Add(relative);
		}
	}
}
