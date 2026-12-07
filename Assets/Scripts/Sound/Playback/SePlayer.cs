using System.Collections.Generic;
using UnityEngine;

namespace SoundSystem
{
	/// <summary>効果音ごとの同時再生数と待ち時間を確認して、再生できる場合だけ音源を借ります。</summary>
	internal sealed class SePlayer
	{
		private readonly AudioSourcePool m_Pool;
		private readonly List<CooldownEntry> m_Cooldowns = new List<CooldownEntry>();

		private struct CooldownEntry
		{
			public SoundData Data { get; set; }
			public Transform Emitter { get; set; }
			public double Until { get; set; }
		}

		internal SePlayer(AudioSourcePool pool)
		{
			m_Pool = pool;
		}

		internal bool TryRent(SoundData data, Transform origin, out SoundVoice voice, out SoundHandle handle)
		{
			voice = null;
			handle = default;
			double now = AudioSettings.dspTime;
			Transform emitter = data.CooldownPerEmitter ? origin : null;
			foreach (CooldownEntry entry in m_Cooldowns)
			{
				if (entry.Data == data && ReferenceEquals(entry.Emitter, emitter) && now < entry.Until)
				{
					return false;
				}
			}
			if (data.MaxInstances > 0 && m_Pool.CountPlaying(data) >= data.MaxInstances)
			{
				return false;
			}
			if (!m_Pool.TryRent(out voice, out handle, data.Priority))
			{
				return false;
			}
			// 上限などで再生を断ったときは、次の再生までの待ち時間を延ばしません。
			if (data.Cooldown > 0f)
			{
				m_Cooldowns.Add(new CooldownEntry { Data = data, Emitter = emitter, Until = now + data.Cooldown });
			}
			return true;
		}

		internal void ClearExpired()
		{
			double now = AudioSettings.dspTime;
			for (int i = m_Cooldowns.Count - 1; i >= 0; i--)
			{
				if (now >= m_Cooldowns[i].Until)
				{
					int last = m_Cooldowns.Count - 1;
					m_Cooldowns[i] = m_Cooldowns[last];
					m_Cooldowns.RemoveAt(last);
				}
			}
		}
	}
}
