using System.Collections.Generic;
using UnityEngine;

namespace SoundSystem
{
	/// <summary>音源を上限まで用意し、空いている音源を貸し出して返却時に回収します。</summary>
	/// <remarks>
	/// 各音源の番号は生成順に固定します。空き番号だけを別に保管するため、
	/// 返却のたびに番号が変わることはありません。
	/// </remarks>
	internal sealed class AudioSourcePool
	{
		private readonly Transform m_Parent;
		private readonly int m_MaxSize;
		private readonly List<SoundVoice> m_Voices;
		private readonly Stack<int> m_Available;
		// 古い識別子から、破棄済みのプールや音源を参照し続けないための発行元識別用です。
		private readonly object m_Owner = new object();

		internal AudioSourcePool(Transform parent, int initialSize, int maxSize)
		{
			m_Parent = parent;
			m_MaxSize = maxSize;
			m_Voices = new List<SoundVoice>(initialSize);
			m_Available = new Stack<int>(initialSize);
			for (int i = 0; i < initialSize; i++)
			{
				AddVoice();
			}
		}

		private void AddVoice()
		{
			int slot = m_Voices.Count;
			m_Voices.Add(new SoundVoice(m_Parent));
			m_Available.Push(slot);
		}

		/// <summary>空いている音源とその識別子を貸し出します。上限まで使用中ならfalseを返します。</summary>
		internal bool TryRent(out SoundVoice voice, out SoundHandle handle)
		{
			if (m_Available.Count == 0)
			{
				// 同じフレームで自然終了した音も次の再生に使えるようにします。
				CollectFinished();
				if (m_Available.Count == 0)
				{
					if (m_Voices.Count >= m_MaxSize)
					{
						voice = null;
						handle = default;
						return false;
					}
					AddVoice();
				}
			}

			int slot = m_Available.Pop();
			voice = m_Voices[slot];
			voice.BeginLease();
			handle = new SoundHandle(m_Owner, slot, voice.Generation);
			return true;
		}

		/// <summary>発行元と世代が一致する貸し出しだけを終了します。</summary>
		internal bool Stop(SoundHandle handle)
		{
			if (Resolve(handle) == null)
			{
				return false;
			}
			Return(handle.Slot);
			return true;
		}

		internal SoundVoice Resolve(SoundHandle handle)
		{
			if (!ReferenceEquals(handle.Owner, m_Owner))
			{
				return null;
			}
			SoundVoice voice = m_Voices[handle.Slot];
			return voice.InUse && voice.Generation == handle.Generation ? voice : null;
		}

#if UNITY_EDITOR
		internal bool TryInspect(AudioSource source, out SoundData data, out Transform target, out SoundHandle handle)
		{
			for (int i = 0; i < m_Voices.Count; i++)
			{
				SoundVoice voice = m_Voices[i];
				if (voice.InUse && voice.Source == source)
				{
					data = voice.Data;
					target = voice.FollowTarget;
					handle = new SoundHandle(m_Owner, i, voice.Generation);
					return true;
				}
			}
			data = null;
			target = null;
			handle = default;
			return false;
		}
#endif

		internal int CountPlaying(SoundData data)
		{
			CollectFinished();
			int count = 0;
			foreach (SoundVoice voice in m_Voices)
			{
				if (voice.Data == data)
				{
					count++;
				}
			}
			return count;
		}

		internal void CollectFinished()
		{
			for (int i = 0; i < m_Voices.Count; i++)
			{
				if (m_Voices[i].UpdatePositionAndCheckFinished())
				{
					Return(i);
				}
			}
		}

		internal void StopAll()
		{
			for (int i = 0; i < m_Voices.Count; i++)
			{
				if (m_Voices[i].InUse)
				{
					Return(i);
				}
			}
		}

		private void Return(int slot)
		{
			m_Voices[slot].Reset();
			m_Available.Push(slot);
		}

		internal void Dispose()
		{
			foreach (SoundVoice voice in m_Voices)
			{
				voice.Dispose();
			}
		}
	}
}
