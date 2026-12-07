using UnityEngine;
using UnityEngine.Audio;

namespace SoundSystem
{
	/// <summary>同じ用途の音に共通の名前とMixer出力先を与えます。アセットの追加で分類を増やせます。</summary>
	[CreateAssetMenu(fileName = "SoundCategory", menuName = "Sound/Sound Category")]
	public sealed class SoundCategory : ScriptableObject
	{
		[Tooltip("このカテゴリの音をまとめて送るMixerグループです。空欄ならUnityの標準出力を使います。")]
		[SerializeField] private AudioMixerGroup m_OutputMixerGroup;

		[Range(-80f, 0f), Tooltip("この分類のすべての音をまとめて小さくします。0 dBは元の音量、-80 dBは無音です。再生中にも調整できます。")]
		[SerializeField] private float m_AttenuationDb;

		[System.NonSerialized] private float m_Gain = 1f;
		internal float Gain => m_Gain;

		private void OnEnable() => UpdateGain();
		private void OnValidate() => UpdateGain();
		private void UpdateGain() => m_Gain = m_AttenuationDb <= -80f ? 0f : Mathf.Pow(10f, m_AttenuationDb / 20f);

		public AudioMixerGroup OutputMixerGroup => m_OutputMixerGroup;
	}
}
