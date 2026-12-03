using UnityEngine;

namespace SoundSystem
{
	/// <summary>AudioSourceの上限を超えた分だけ、この音源のサンプルに掛けます。</summary>
	[DisallowMultipleComponent]
	public sealed class SoundClipGainFilter : MonoBehaviour
	{
		private volatile float m_Target = 1f;
		private int m_Lease;
		private int m_LastLease;
		private float m_Previous = 1f;
		internal float Gain => m_Target;

		internal void Apply(float gain, bool newLease)
		{
			m_Target = gain;
			if (newLease) System.Threading.Interlocked.Increment(ref m_Lease);
		}

		private void OnAudioFilterRead(float[] data, int channels)
		{
			int lease = System.Threading.Volatile.Read(ref m_Lease);
			float target = m_Target;
			if (lease != m_LastLease)
			{
				m_LastLease = lease;
				m_Previous = target;
			}
			if (target == 1f && m_Previous == 1f) return;
			int frames = data.Length / channels;
			if (frames == 0) return;
			float gain = m_Previous;
			float step = (target - gain) / frames;
			for (int i = 0; i < data.Length;)
			{
				gain += step;
				for (int channel = 0; channel < channels; channel++) data[i++] *= gain;
			}
			m_Previous = target;
		}
	}
}
