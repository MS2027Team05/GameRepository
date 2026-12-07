using System;
using UnityEngine;

namespace SoundSystem
{
	/// <summary>
	/// 音源ごとの空間音響設定を保持します。
	/// </summary>
	/// <remarks>SoundDataのInspectorにまとめて表示します。複数の音が同じ設定を読むため、再生中は共有カーブを変更しません。</remarks>
	[Serializable]
	public sealed class SoundSpatialSettings
	{
		[Header("空間音響")]
		[Tooltip("距離や方向の影響を受ける割合です。0は2D、1は完全な3Dです。空間音響用には0より大きい値を設定します。")]
		[SerializeField, Range(0f, 1f)] private float m_SpatialBlend;
		[Tooltip("音量が下がり始める基準距離(ワールド単位)です。0より大きく、最大距離より小さい値にします。")]
		[SerializeField, Min(0f)] private float m_MinDistance;
		[Tooltip("距離による音量変化の終点(ワールド単位)です。その地点での音量は減衰方式とカーブで決まります。")]
		[SerializeField, Min(0f)] private float m_MaxDistance;
		[Tooltip("距離で音量が下がる形です。Linearは直線、Logarithmicは近くで大きく変化し、Customは下のカーブを使います。")]
		[SerializeField] private AudioRolloffMode m_RolloffMode;
		[Tooltip("Custom用の音量カーブです。横は近くから遠くまでの割合、縦は音量倍率です。0から1へ上がる標準プリセットは、選ぶと近くで1、遠くで0の減衰に変換されます。終点が0なら最大距離以遠は無音です。")]
		[SerializeField] private AnimationCurve m_VolumeRolloff;
		[Tooltip("音源が近づいたり遠ざかったりするときの音の高さの変化量です。0で無効になります。")]
		[SerializeField, Range(0f, 5f)] private float m_DopplerLevel;
		[Tooltip("3D音のチャンネルを広げる角度(度)です。小さいほど音が狭い方向にまとまります。")]
		[SerializeField, Range(0f, 360f)] private float m_Spread;
		[Tooltip("残響を付ける領域(Reverb Zone)へ送る音の量です。0で送らず、1で標準の量になります。")]
		[SerializeField, Range(0f, 1.1f)] private float m_ReverbZoneMix;

		[Header("遮蔽 (壁越しの聞こえ方)")]
		[Tooltip("音を遮る壁・床のレイヤーを選びます。Nothingなら遮蔽は無効です。ボールやプレイヤー自身は選択から外します。")]
		[SerializeField] private LayerMask m_OcclusionLayers;
		[Tooltip("壁越しに残す音量の割合です。1は元の音量、0.5は半分、0は無音です。")]
		[SerializeField, Range(0f, 1f)] private float m_BlockedGain;
		[Tooltip("壁越しに通す音の高さの目安です(Hz)。低い値ほど高音が削られ、こもって聞こえます。")]
		[SerializeField, Range(10f, 22000f)] private float m_BlockedCutoff;

		internal int OcclusionLayers => m_OcclusionLayers.value;
		internal float BlockedGain => m_BlockedGain;
		internal float BlockedCutoff => Mathf.Clamp(m_BlockedCutoff, 10f, 22000f);

		public float SpatialBlend => m_SpatialBlend;
		public float MinDistance => m_MinDistance;
		public float MaxDistance => m_MaxDistance;
		public AudioRolloffMode RolloffMode => m_RolloffMode;
		// 共有設定のため、取得したカーブを実行時に直接変更しないこと。
		public AnimationCurve VolumeRolloff => m_VolumeRolloff;
		public float DopplerLevel => m_DopplerLevel;
		public float Spread => m_Spread;
		public float ReverbZoneMix => m_ReverbZoneMix;

		/// <summary>標準の上昇プリセットを音量減衰に変換します。中間キーの位置と曲線の緩急を保ちます。</summary>
		internal void OrientRolloffPreset()
		{
			if (m_VolumeRolloff == null || m_VolumeRolloff.length < 2)
			{
				return;
			}
			Keyframe first = m_VolumeRolloff[0];
			Keyframe last = m_VolumeRolloff[m_VolumeRolloff.length - 1];
			if (first.time != 0f || first.value != 0f || last.time != 1f || last.value != 1f)
			{
				return;
			}
			Keyframe[] keys = m_VolumeRolloff.keys;
			for (int i = 0; i < keys.Length; i++)
			{
				keys[i].value = 1f - keys[i].value;
				if (!float.IsInfinity(keys[i].inTangent))
				{
					keys[i].inTangent = -keys[i].inTangent;
				}
				if (!float.IsInfinity(keys[i].outTangent))
				{
					keys[i].outTangent = -keys[i].outTangent;
				}
			}
			m_VolumeRolloff.keys = keys;
		}

		/// <summary>
		/// 空間音響を使用する際の設定を検証します。
		/// </summary>
		public bool TryValidate(out string error)
		{
			if (!(m_SpatialBlend > 0f && m_SpatialBlend <= 1f))
			{
				error = "空間音響を使用する場合、Spatial Blendは0より大きく1以下に設定してください。";
				return false;
			}

			if (!(m_MinDistance > 0f && m_MaxDistance > m_MinDistance) || float.IsInfinity(m_MaxDistance))
			{
				error = "距離は0 < Min Distance < Max Distanceとなるように設定してください。";
				return false;
			}

			if (m_RolloffMode == AudioRolloffMode.Custom)
			{
				if (m_VolumeRolloff == null || m_VolumeRolloff.length < 2)
				{
					error = "カスタム減衰カーブには2個以上のキーが必要です。";
					return false;
				}

				for (int i = 0; i < m_VolumeRolloff.length; i++)
				{
					Keyframe key = m_VolumeRolloff[i];
					if (!(key.time >= 0f && key.time <= 1f && key.value >= 0f && key.value <= 1f))
					{
						error = "減衰カーブのキーの横軸と縦軸は0～1の範囲に設定してください。";
						return false;
					}
				}
			}

			error = string.Empty;
			return true;
		}
	}
}
