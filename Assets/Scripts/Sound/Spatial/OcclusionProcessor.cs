using UnityEngine;

namespace SoundSystem
{
	/// <summary>この端末のListenerと音源の間に壁があるかを調べ、壁越しの音量と高音を調整します。</summary>
	/// <remarks>遮蔽を使う音源にだけ追加します。プールへの返却時に効果を解除し、次回も同じフィルターを使います。</remarks>
	[DisallowMultipleComponent, RequireComponent(typeof(AudioLowPassFilter))]
	public sealed class OcclusionProcessor : MonoBehaviour
	{
		private static readonly Unity.Profiling.ProfilerMarker m_ProbeMarker = new Unity.Profiling.ProfilerMarker("Sound.Occlusion.Linecast");
		private AudioLowPassFilter m_Filter;
		private double m_NextProbe;
		private bool m_HasSample;
		private float m_Blend;
		public bool IsBlocked { get; private set; }
		internal float Gain { get; private set; } = 1f;

		private void Awake()
		{
			m_Filter = GetComponent<AudioLowPassFilter>();
			Clear();
		}

		/// <summary>見通しを毎秒最大10回調べます。初回は即時適用し、その後は約0.15秒で聞こえ方を切り替えます。</summary>
		internal void Tick(SoundSpatialSettings settings, Vector3 listener)
		{
			double now = Time.unscaledTimeAsDouble;
			if (now >= m_NextProbe)
			{
				using (m_ProbeMarker.Auto())
				{
					IsBlocked = Physics.Linecast(listener, transform.position, settings.OcclusionLayers, QueryTriggerInteraction.Ignore);
				}
				m_NextProbe = now + 0.1;
			}
			float target = IsBlocked ? 1f : 0f;
			m_Blend = m_HasSample ? Mathf.MoveTowards(m_Blend, target, Time.unscaledDeltaTime / 0.15f) : target;
			m_HasSample = true;
			Gain = Mathf.Lerp(1f, settings.BlockedGain, m_Blend);
			m_Filter.enabled = m_Blend > 0f;
			if (m_Filter.enabled)
			{
				m_Filter.cutoffFrequency = Mathf.Lerp(22000f, settings.BlockedCutoff, m_Blend);
			}
		}

		internal void Clear()
		{
			m_HasSample = false;
			IsBlocked = false;
			m_NextProbe = 0d;
			m_Blend = 0f;
			Gain = 1f;
			m_Filter.enabled = false;
		}
	}
}
