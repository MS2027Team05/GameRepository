using UnityEngine;

namespace SoundSystem
{
	/// <summary>
	/// サウンドシステム全体で共有する設定を保持します。
	/// </summary>
	/// <remarks>SoundManagerが起動時に読み取り、初めに用意する音源数と、追加で確保できる上限を決めます。</remarks>
	[CreateAssetMenu(fileName = "SoundSettings", menuName = "Sound/Sound Settings")]
	public sealed class SoundSettings : ScriptableObject
	{
		[Header("SE音源プール")]
		[Tooltip("起動時に用意するSE音源の数です。0なら最初に音を鳴らすときに作ります。最大数以下に設定します。")]
		[SerializeField, Min(0)] private int m_InitialPoolSize;
		[Tooltip("同時に使えるSE音源の上限です。1以上にします。すべて使用中のとき、新しい音は再生されません。")]
		[SerializeField, Min(1)] private int m_MaxPoolSize;

		[Header("シーン遷移時の音声設定")]
		[SerializeField, Min(0f), Tooltip("決定音を終了させるまでの最大秒数です。0なら即時停止します。")]
		private float m_SceneExitSeSeconds;
		[SerializeField, Min(0f), Tooltip("シーン遷移前にBGMをフェードアウトする秒数です。0なら即時停止します。")]
		private float m_SceneExitBgmSeconds;

		internal float SceneExitSeSeconds => float.IsFinite(m_SceneExitSeSeconds) ? Mathf.Max(0f, m_SceneExitSeSeconds) : 0f;
		internal float SceneExitBgmSeconds => float.IsFinite(m_SceneExitBgmSeconds) ? Mathf.Max(0f, m_SceneExitBgmSeconds) : 0f;

		public int InitialPoolSize => m_InitialPoolSize;
		public int MaxPoolSize => m_MaxPoolSize;

		/// <summary>
		/// 音源プールの容量設定を検証します。
		/// </summary>
		public bool TryValidate(out string error)
		{
			if (m_InitialPoolSize < 0 || m_MaxPoolSize < 1 || m_InitialPoolSize > m_MaxPoolSize)
			{
				error = "プール容量は0 <= Initial Pool Size <= Max Pool SizeかつMax Pool Size >= 1に設定してください。";
				return false;
			}

			error = string.Empty;
			return true;
		}
	}
}
