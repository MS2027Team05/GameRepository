namespace SoundSystem
{
	/// <summary>前の曲を消しながら次の曲を開始するため、BGM専用の音源を最大2台使います。</summary>
	/// <remarks>切り替え中にさらに曲が指定されたら、最も古い曲を返却して新しい曲を受け付けます。</remarks>
	internal sealed class BgmPlayer
	{
		private readonly AudioSourcePool m_Pool;
		private SoundHandle m_Current;
		private SoundHandle m_Previous;

		internal BgmPlayer(AudioSourcePool pool)
		{
			m_Pool = pool;
		}

		internal bool TryRent(ref float fadeIn, out SoundVoice voice, out SoundHandle handle)
		{
			m_Pool.Stop(m_Previous);
			if (!m_Pool.TryRent(out voice, out handle))
			{
				return false;
			}
			var current = m_Pool.Resolve(m_Current);
			if (current != null)
			{
				m_Previous = m_Current;
				// 得点ですでに消え始めた曲は、そのフェードを最後まで進めます。
				if (!current.IsFadingOut)
				{
					fadeIn = UnityEngine.Mathf.Max(fadeIn, current.Data.FadeOutDuration);
					if (fadeIn > 0f) current.BeginFadeOut(fadeIn);
					else m_Pool.Stop(m_Previous);
				}
			}
			m_Current = handle;
			return true;
		}

		internal void StopCurrent()
		{
			SoundVoice current = m_Pool.Resolve(m_Current);
			if (current == null)
			{
				return;
			}
			m_Previous = m_Current;
			m_Current = default;
			if (current.Data.FadeOutDuration > 0f)
			{
				current.BeginFadeOut(current.Data.FadeOutDuration);
			}
			else
			{
				m_Pool.Stop(m_Previous);
			}
		}
	}
}
