using System.Collections.Generic;
using UnityEngine;

namespace SoundSystem
{
	/// <summary>音源を再利用し、上限に達した場合は優先度に応じて単発音を入れ替えます。</summary>
	internal sealed class AudioSourcePool
	{
		internal static event System.Action<SoundHandle> VoiceReturned;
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

		/// <summary>終了済みの音源を回収しても上限に達している場合は、指定した優先度より低い単発音を入れ替えられるときだけ貸し出します。</summary>
		internal bool TryRent(out SoundVoice voice, out SoundHandle handle, int priority = -1)
		{
			if (m_Available.Count == 0)
			{
				// 同じフレームで自然終了した音も次の再生に使えるようにします。
				CollectFinished();
				if (m_Available.Count == 0)
				{
					if (m_Voices.Count < m_MaxSize)
					{
						AddVoice();
					}
					else if (!TryReleaseLowerPriority(priority))
					{
						voice = null;
						handle = default;
						return false;
					}
				}
			}

			int slot = m_Available.Pop();
			voice = m_Voices[slot];
			voice.BeginLease();
			handle = new SoundHandle(m_Owner, slot, voice.Generation);
			return true;
		}

		/// <summary>満杯時だけ、重要度が低い単発音を探します。同順位なら小さく聞こえる音、次に古い音を選びます。</summary>
		private bool TryReleaseLowerPriority(int priority)
		{
			if (priority < 0) return false;
			int selected = -1;
			for (int i = 0; i < m_Voices.Count; i++)
			{
				SoundVoice voice = m_Voices[i];
				if (voice.Source.loop || voice.Data.Priority <= priority) continue;
				if (selected < 0 || voice.IsLessImportantThan(m_Voices[selected])) selected = i;
			}
			if (selected < 0) return false;
			Return(selected);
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

		internal void CollectFinished(bool updateVoices = false)
		{
			for (int i = 0; i < m_Voices.Count; i++)
			{
				SoundVoice voice = m_Voices[i];
				if (updateVoices ? voice.UpdatePositionAndCheckFinished() : voice.HasFinished)
				{
					Return(i);
				}
			}
		}

		/// <summary>旧シーンの曲を現在の音量から消し、フェードが終わった音源を通常の更新で回収します。</summary>
		internal void FadeOutScene(UnityEngine.SceneManagement.Scene scene)
		{
			for (int i = 0; i < m_Voices.Count; i++)
			{
				SoundVoice voice = m_Voices[i];
				if (voice.InUse && voice.OriginScene == scene && !voice.FadeOutOnSceneExit())
				{
					Return(i);
				}
			}
		}

		internal bool HasActiveVoices => m_Available.Count < m_Voices.Count;

		// クロスフェード中の旧曲も含め、すべてのBGM音源の終了を待てるようにします。
		internal double FadeOutForTransition(float seconds)
		{
			CollectFinished();
			double remaining = 0d;
			for (int i = 0; i < m_Voices.Count; i++)
			{
				SoundVoice voice = m_Voices[i];
				if (!voice.InUse) continue;
				if (!voice.FadeOutOnSceneExit(seconds))
				{
					Return(i);
					continue;
				}

				if (voice.IsMusic) SoundManager.ReportBgmDebug(voice.Source.clip, "遷移フェードアウト開始");
				remaining = System.Math.Max(remaining, voice.RemainingFadeOutSeconds);
			}
			return remaining;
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
			SoundVoice voice = m_Voices[slot];
			if (voice.IsMusic) SoundManager.ReportBgmDebug(voice.Source.clip, "再生終了");
			VoiceReturned?.Invoke(new SoundHandle(m_Owner, slot, voice.Generation));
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
