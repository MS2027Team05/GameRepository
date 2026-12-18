using System;
using UnityEngine;

/// <summary>
/// 触手の各ステートで使用するメッシュと描画範囲を男女共通で管理します。
/// </summary>
[CreateAssetMenu(menuName = "Game/Tentacle Mesh Settings")]
public sealed class TentacleMeshSettings : ScriptableObject
{
	[Serializable]
	private struct MeshEntry
	{
		[SerializeField] private string m_StatePath;
		[SerializeField] private Mesh m_Mesh;
		[SerializeField] private Bounds m_LocalBounds;
		[Tooltip("連続する形状を補間する際、BlendShapeの合計を100%に保ちます。")]
		[SerializeField] private bool m_NormalizeBlendShapeWeights;
		[SerializeField] private AnimationCurve m_Visibility;
		[SerializeField] private float m_VisibilityClipLength;

		public int StateHash => Animator.StringToHash(m_StatePath);
		public Mesh Mesh => m_Mesh;
		public Bounds LocalBounds => m_LocalBounds;
		public bool NormalizeBlendShapeWeights => m_NormalizeBlendShapeWeights;
		public AnimationCurve Visibility => m_Visibility;
		public float VisibilityClipLength => m_VisibilityClipLength;
	}

	[SerializeField] private MeshEntry[] m_Entries;

	public bool TryGetMesh(int stateHash, out Mesh mesh, out Bounds localBounds, out bool normalizeBlendShapeWeights)
		=> TryGetMesh(stateHash, out mesh, out localBounds, out normalizeBlendShapeWeights, out _, out _);

	public bool TryGetMesh(int stateHash, out Mesh mesh, out Bounds localBounds, out bool normalizeBlendShapeWeights,
		out AnimationCurve visibility, out float visibilityClipLength)
	{
		if (m_Entries != null)
		{
			foreach (MeshEntry entry in m_Entries)
			{
				if (entry.StateHash != stateHash || entry.Mesh == null) continue;
				mesh = entry.Mesh;
				localBounds = entry.LocalBounds;
				normalizeBlendShapeWeights = entry.NormalizeBlendShapeWeights;
				visibility = entry.Visibility;
				visibilityClipLength = entry.VisibilityClipLength;
				return true;
			}
		}
		mesh = null;
		localBounds = default;
		normalizeBlendShapeWeights = false;
		visibility = null;
		visibilityClipLength = 0f;
		return false;
	}
}
