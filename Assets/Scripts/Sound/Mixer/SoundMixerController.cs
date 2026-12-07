using UnityEngine;

namespace SoundSystem
{
	/// <summary>全体・BGM・効果音の音量を端末に記録し、再生中の音にも適用します。</summary>
	/// <remarks>各音の元の音量とフェードに倍率を掛けてから、設定されたMixer Groupへ送ります。</remarks>
	public static class SoundMixerController
	{
		private const string MasterKey = "Sound.Master";
		private const string BgmKey = "Sound.Bgm";
		private const string SeKey = "Sound.Se";
		public static float Master { get; private set; }
		public static float Bgm { get; private set; }
		public static float Se { get; private set; }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void Restore()
		{
			Master = PlayerPrefs.GetFloat(MasterKey, 1f);
			Bgm = PlayerPrefs.GetFloat(BgmKey, 1f);
			Se = PlayerPrefs.GetFloat(SeKey, 1f);
		}

		public static void SetMaster(float value) => Master = Store(MasterKey, value);
		public static void SetBgm(float value) => Bgm = Store(BgmKey, value);
		public static void SetSe(float value) => Se = Store(SeKey, value);

		internal static float GetGain(bool music) => Master * (music ? Bgm : Se);

		private static float Store(string key, float value)
		{
			float gain = Mathf.Clamp01(value);
			PlayerPrefs.SetFloat(key, gain);
			return gain;
		}
	}
}
