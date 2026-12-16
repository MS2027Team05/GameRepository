using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using VertexKey = System.ValueTuple<UnityEngine.Vector3Int, UnityEngine.Vector2Int>;

/// <summary>
/// 面の頂点順で方向素材を対応付け、いずれかの素材で分かれた頂点を共通メッシュでも分けます。
/// </summary>
internal static class TentacleBlendMeshTopology
{
	internal static (Mesh Mesh, int[][] Maps) Create(Mesh[] sources)
	{
		Mesh center = sources[0];
		int[][] triangles = Enumerable.Range(0, center.subMeshCount).Select(index => center.GetTriangles(index)).ToArray();
		int[][] maps = new int[sources.Length][];
		maps[0] = Enumerable.Range(0, center.vertexCount).ToArray();
		VertexKey[] centerKeys = GetVertexKeys(center);
		for (int direction = 1; direction < sources.Length; direction++)
			MergeDirection(sources[direction], direction, triangles, maps, centerKeys);
		return (CopyCenter(center, triangles, maps[0]), maps);
	}

	private static void MergeDirection(Mesh source, int direction, int[][] triangles, int[][] maps, VertexKey[] centerKeys)
	{
		if (source.subMeshCount != triangles.Length)
			throw new InvalidOperationException("触手のサブメッシュ数が一致しません。");

		VertexKey[] keys = GetVertexKeys(source);
		var vertices = new Dictionary<(int Previous, int Direction), int>();
		List<int>[] nextMaps = Enumerable.Range(0, direction + 1).Select(_ => new List<int>()).ToArray();
		for (int subMesh = 0; subMesh < triangles.Length; subMesh++)
		{
			int[] target = triangles[subMesh];
			int[] indices = source.GetTriangles(subMesh);
			if (target.Length != indices.Length)
				throw new InvalidOperationException("触手の面数が一致しません。");

			var faces = new Dictionary<(VertexKey, VertexKey, VertexKey), (int, int, int)>();
			for (int index = 0; index < indices.Length; index += 3)
			{
				int a = indices[index], b = indices[index + 1], c = indices[index + 2];
				if (!faces.TryAdd((keys[a], keys[b], keys[c]), (a, b, c)) ||
					!faces.TryAdd((keys[b], keys[c], keys[a]), (b, c, a)) ||
					!faces.TryAdd((keys[c], keys[a], keys[b]), (c, a, b)))
					throw new InvalidOperationException("位置とUVで区別できない触手の面があります。");
			}
			for (int index = 0; index < target.Length; index += 3)
			{
				var key = (centerKeys[maps[0][target[index]]],
					centerKeys[maps[0][target[index + 1]]], centerKeys[maps[0][target[index + 2]]]);
				if (!faces.TryGetValue(key, out var face))
					throw new InvalidOperationException("位置とUVが一致する触手の面を取得できません。");
				target[index] = MapCorner(target[index], face.Item1);
				target[index + 1] = MapCorner(target[index + 1], face.Item2);
				target[index + 2] = MapCorner(target[index + 2], face.Item3);
			}
		}
		for (int index = 0; index <= direction; index++) maps[index] = nextMaps[index].ToArray();

		int MapCorner(int previous, int next)
		{
			if (vertices.TryGetValue((previous, next), out int vertex)) return vertex;
			vertex = vertices.Count;
			vertices.Add((previous, next), vertex);
			for (int index = 0; index < direction; index++) nextMaps[index].Add(maps[index][previous]);
			nextMaps[direction].Add(next);
			return vertex;
		}
	}

	private static VertexKey[] GetVertexKeys(Mesh mesh)
	{
		const float precision = 100000f;
		Vector2[] uv = mesh.uv;
		Vector3[] positions = mesh.vertices;
		return positions.Select((position, index) => (
			Vector3Int.RoundToInt(position * precision),
			Vector2Int.RoundToInt(uv[index] * precision))).ToArray();
	}

	private static Mesh CopyCenter(Mesh source, int[][] triangles, int[] map)
	{
		Mesh mesh = new Mesh
		{
			indexFormat = map.Length > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16,
			vertices = Remap(source.vertices),
			normals = Remap(source.normals),
			tangents = Remap(source.tangents),
			boneWeights = Remap(source.boneWeights),
			bindposes = source.bindposes,
			subMeshCount = triangles.Length
		};
		if (source.HasVertexAttribute(VertexAttribute.Color)) mesh.colors = Remap(source.colors);
		for (int channel = 0; channel < 8; channel++)
		{
			var attribute = (VertexAttribute)((int)VertexAttribute.TexCoord0 + channel);
			if (!source.HasVertexAttribute(attribute)) continue;
			switch (source.GetVertexAttributeDimension(attribute))
			{
				case 2:
					var uv2 = new List<Vector2>();
					source.GetUVs(channel, uv2);
					mesh.SetUVs(channel, Remap(uv2.ToArray()));
					break;
				case 3:
					var uv3 = new List<Vector3>();
					source.GetUVs(channel, uv3);
					mesh.SetUVs(channel, Remap(uv3.ToArray()));
					break;
				default:
					var uv4 = new List<Vector4>();
					source.GetUVs(channel, uv4);
					mesh.SetUVs(channel, Remap(uv4.ToArray()));
					break;
			}
		}
		for (int subMesh = 0; subMesh < triangles.Length; subMesh++) mesh.SetTriangles(triangles[subMesh], subMesh, false);
		return mesh;

		T[] Remap<T>(T[] values) => values.Length == 0 ? values : map.Select(index => values[index]).ToArray();
	}
}
