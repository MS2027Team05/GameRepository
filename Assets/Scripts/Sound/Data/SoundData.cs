using UnityEngine;
using UnityEngine.Audio;

namespace SoundSystem
{
	public enum ESoundPosition
	{
		[InspectorName("2D")] TwoDimensional,
		[InspectorName("座標指定")] WorldPosition,
		[InspectorName("対象に追従")] Attached
	}

	public enum ESoundLifetime
	{
		[InspectorName("シーン内")] Scene,
		[InspectorName("対象の生存中")] Target,
		[InspectorName("永続")] Persistent
	}

	/// <summary>
	/// 音声素材と再生設定を保持する共有データです。
	/// 再生中の状態は保持しません。
	/// </summary>
	/// <remarks>ゲーム側は同じ設定を複数回指定できます。再生位置や終了状態は再生ごとのSoundVoiceが管理します。</remarks>
	[CreateAssetMenu(fileName = "SoundData", menuName = "Sound/Sound Data")]
	public sealed class SoundData : ScriptableObject, ISerializationCallbackReceiver
	{
		[Header("音の分類")]
		[InspectorName("カテゴリ"), Tooltip("BGM・SE・UI・Voice・Ambientなどの分類アセットを選びます。カテゴリには共通のMixer出力先を指定できます。")]
		[SerializeField] private SoundCategory m_Category;
		[InspectorName("再生位置"), Tooltip("2Dは画面全体、座標指定は発生時の位置、対象に追従は移動する対象の位置から聞こえます。")]
		[SerializeField] private ESoundPosition m_Position;
		[InspectorName("ループ再生"), Tooltip("オフは単発、オンは繰り返しです。ループ中でも寿命に達するか停止指示を受けると終了します。")]
		[SerializeField] private bool m_Loop;
		[InspectorName("寿命"), Tooltip("シーン内は発生元のシーン終了時、対象の生存中は対象の非アクティブ化・破棄時に停止します。永続はシーンを越えます。単発の自然終了と明示停止は全方式で有効です。")]
		[SerializeField] private ESoundLifetime m_Lifetime;

		[Header("音声素材")]
		[Tooltip("再生する音声素材(AudioClip)を登録します。複数ある場合は再生のたびに1つを選びます。空の要素があると再生できません。")]
		[SerializeField, InspectorName("クリップと個別音量")] private ClipEntry[] m_Entries;
		// 以前のアセットを読み込むため、旧配列のシリアライズ名を保持します。
		[SerializeField, HideInInspector] private AudioClip[] m_Clips;

		[System.Serializable]
		internal sealed class ClipEntry
		{
			[SerializeField, Tooltip("この行で再生する音声素材です。")] private AudioClip m_Clip;
			[SerializeField, Range(0f, 4f), Tooltip("この素材だけの音量倍率です。1は原音、0は無音です。大きくすると出力が音割れする場合があります。")] private float m_Gain = 1f;
			[SerializeField, HideInInspector] private string m_Id;

			internal AudioClip Clip => m_Clip;
			internal float Gain => Mathf.Clamp(m_Gain, 0f, 4f);
			internal string Id => m_Id;
			internal void AssignId() => m_Id = System.Guid.NewGuid().ToString("N");

			internal ClipEntry(AudioClip clip)
			{
				m_Clip = clip;
				AssignId();
			}
		}

		public void OnBeforeSerialize() { }

		public void OnAfterDeserialize()
		{
			if (m_Clips == null || m_Clips.Length == 0) return;
			if (m_Entries == null || m_Entries.Length == 0)
				m_Entries = System.Array.ConvertAll(m_Clips, clip => new ClipEntry(clip));
			m_Clips = null;
		}

		internal ClipEntry FindEntry(string id)
		{
			if (string.IsNullOrEmpty(id) || m_Entries == null) return null;
			foreach (ClipEntry entry in m_Entries)
				if (entry != null && entry.Id == id) return entry;
			return null;
		}

		internal ClipEntry GetEntry(int index) => index >= 0 && index < ClipCount ? m_Entries[index] : null;
		[Tooltip("この音だけ別のMixerグループへ送る場合に指定します。空欄ならカテゴリの出力先を使います。")]
		[SerializeField] private AudioMixerGroup m_OutputMixerGroup;

		[Header("再生設定")]
		[Tooltip("この音の基本音量です。0は無音、1は素材本来の音量です。")]
		[SerializeField, Range(0f, 1f)] private float m_Volume;
		[Tooltip("音の高さと再生速度の範囲です。Xが最小、Yが最大で、どちらも1なら元の高さと速さです。0より大きく3以下に設定します。")]
		[SerializeField] private Vector2 m_PitchRange;
		[Tooltip("再生開始から設定音量まで大きくする時間(秒)です。0は瞬時です。")]
		[SerializeField, Min(0f)] private float m_FadeInDuration;
		[Tooltip("音を消すまでにかける時間(秒)です。0は瞬時です。")]
		[SerializeField, Min(0f)] private float m_FadeOutDuration;

		[Header("再生制限")]
		[Tooltip("数字が小さいほど重要な音です。効果音の枠が満杯のときは、優先度の低い単発音と入れ替わります。再生中のループ音は保護されます。")]
		[SerializeField, Range(0, 256)] private int m_Priority;
		[Tooltip("この音を同時に何個まで鳴らすかを指定します。0は音ごとの制限なしです。")]
		[SerializeField, Min(0)] private int m_MaxInstances;
		[Tooltip("この音を再び鳴らせるまでの待ち時間(秒)です。0は待ち時間なしです。")]
		[SerializeField, Min(0f)] private float m_Cooldown;
		[InspectorName("発生元ごとに待ち時間を管理"), Tooltip("オンにすると、同じ音でも別のプレイヤーや物体からは同時に鳴らせます。発生元を指定しない再生は共通の待ち時間を使います。")]
		[SerializeField] private bool m_CooldownPerEmitter;

		[Header("空間音響設定")]
		[Tooltip("3D再生時の聴こえ方を設定します。開くと距離や減衰カーブを編集できます。2D再生では使いません。")]
		[SerializeField] private SoundSpatialSettings m_SpatialSettings;

		internal int Revision { get; private set; }

		private void OnValidate()
		{
			if (m_Entries != null)
			{
				var ids = new System.Collections.Generic.HashSet<string>();
				foreach (var entry in m_Entries)
				{
					if (entry == null) continue;
					if (string.IsNullOrEmpty(entry.Id) || !ids.Add(entry.Id))
					{
						entry.AssignId();
						ids.Add(entry.Id);
					}
				}
			}
			m_SpatialSettings?.OrientRolloffPreset();
			Revision++;
		}

		public int ClipCount => m_Entries?.Length ?? 0;
		public SoundCategory Category => m_Category;
		public ESoundPosition Position => m_Position;
		public ESoundLifetime Lifetime => m_Lifetime;
		public AudioMixerGroup OutputMixerGroup => m_OutputMixerGroup != null ? m_OutputMixerGroup : m_Category?.OutputMixerGroup;
		public float Volume => m_Volume;
		public Vector2 PitchRange => m_PitchRange;
		public bool Loop => m_Loop;
		public float FadeInDuration => m_FadeInDuration;
		public float FadeOutDuration => m_FadeOutDuration;
		public int Priority => m_Priority;
		public int MaxInstances => m_MaxInstances;
		public float Cooldown => m_Cooldown;
		internal bool CooldownPerEmitter => m_CooldownPerEmitter;
		public SoundSpatialSettings SpatialSettings => m_SpatialSettings;

		/// <summary>
		/// 指定したインデックスの音声素材を取得します。
		/// </summary>
		public AudioClip GetClip(int index)
		{
			return GetEntry(index)?.Clip;
		}

		/// <summary>
		/// 2Dと3Dに共通する再生設定を検証します。
		/// </summary>
		public bool TryValidate(out string error)
		{
			if (ClipCount == 0)
			{
				error = "AudioClipが登録されていません。";
				return false;
			}

			for (int i = 0; i < ClipCount; i++)
			{
				if (GetClip(i) == null)
				{
					error = "AudioClipに未設定の要素があります。";
					return false;
				}
			}

			if (!(m_PitchRange.x > 0f && m_PitchRange.y >= m_PitchRange.x && m_PitchRange.y <= 3f))
			{
				error = "Pitch Rangeは0 < X <= Y <= 3となるように設定してください。";
				return false;
			}

			error = string.Empty;
			return true;
		}

		/// <summary>
		/// 空間音響の設定を検証します。
		/// </summary>
		public bool TryValidateSpatial(out string error)
		{
			if (m_SpatialSettings == null)
			{
				error = "空間音響設定がありません。";
				return false;
			}

			return m_SpatialSettings.TryValidate(out error);
		}
	}
}
