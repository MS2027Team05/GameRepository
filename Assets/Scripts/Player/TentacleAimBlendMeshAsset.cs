using UnityEngine;

/// <summary>
/// 大量の変形データを持つ派生メッシュを、再生成可能なバイナリアセットとして保持します。
/// </summary>
[PreferBinarySerialization]
public sealed class TentacleAimBlendMeshAsset : ScriptableObject
{
	[SerializeField] private Mesh m_Mesh;
	public Mesh Mesh => m_Mesh;
}
