using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 頂点の分割・並べ替えを許容し、位置とUVが一致する頂点だけを対応付けます。
/// 対応付け後に面の向きと接続も検証し、近いだけの別頂点への変換を拒否します。
/// </summary>
public static class TentacleVertexMapBuilder
{
	private const float m_Tolerance = 0.00001f;

	public static int[] Build(Mesh target, Mesh source)
	{
		Vector3[] targetPositions = target.vertices;
		Vector3[] sourcePositions = source.vertices;
		Vector2[] targetUv = target.uv;
		Vector2[] sourceUv = source.uv;
		Vector3[] targetNormals = target.normals;
		Vector3[] sourceNormals = source.normals;
		Dictionary<Vector3Int, List<int>> buckets = new Dictionary<Vector3Int, List<int>>();
		for (int index = 0; index < sourcePositions.Length; index++)
		{
			Vector3Int key = Bucket(sourcePositions[index]);
			if (!buckets.TryGetValue(key, out List<int> vertices)) { vertices = new List<int>(); buckets.Add(key, vertices); }
			vertices.Add(index);
		}
		int[] map = new int[targetPositions.Length];
		List<int>[] choices = new List<int>[targetPositions.Length];
		List<int> candidates = new List<int>();
		for (int index = 0; index < targetPositions.Length; index++)
		{
			candidates.Clear();
			Vector3Int key = Bucket(targetPositions[index]);
			for (int x = -1; x <= 1; x++)
				for (int y = -1; y <= 1; y++)
					for (int z = -1; z <= 1; z++)
					{
						if (!buckets.TryGetValue(key + new Vector3Int(x, y, z), out List<int> vertices)) continue;
						foreach (int candidate in vertices)
							if ((sourcePositions[candidate] - targetPositions[index]).sqrMagnitude <= m_Tolerance * m_Tolerance &&
								(sourceUv[candidate] - targetUv[index]).sqrMagnitude <= m_Tolerance * m_Tolerance) candidates.Add(candidate);
					}
			if (candidates.Count > 1 && targetNormals.Length == targetPositions.Length && sourceNormals.Length == sourcePositions.Length)
			{
				candidates.RemoveAll(candidate => (sourceNormals[candidate] - targetNormals[index]).sqrMagnitude > m_Tolerance * m_Tolerance);
			}
			if (candidates.Count == 0)
				throw new InvalidOperationException($"頂点対応を一意に確定できません: target={index}, candidates={candidates.Count}, position={targetPositions[index]}, uv={targetUv[index]}");
			choices[index] = new List<int>(candidates);
		}
		ResolveByFaces(target.triangles, source.triangles, choices);
		int[] representatives = Enumerable.Range(0, source.vertexCount).ToArray();
		for (int index = 0; index < choices.Length; index++)
		{
			List<int> vertices = choices[index];
			map[index] = vertices[0];
			for (int candidate = 1; candidate < vertices.Count; candidate++)
			{
				if (!EquivalentDeformation(source, vertices[0], vertices[candidate]))
					throw new InvalidOperationException($"面の接続でも区別できない頂点に異なる変形があります: target={index}");
				representatives[vertices[candidate]] = representatives[vertices[0]];
			}
		}
		ValidateTriangles(target, source, map, representatives);
		return map;
	}

	private static void ResolveByFaces(int[] target, int[] source, List<int>[] choices)
	{
		HashSet<Vector3Int> faces = new HashSet<Vector3Int>();
		for (int index = 0; index < source.Length; index += 3) faces.Add(Face(source[index], source[index + 1], source[index + 2]));
		List<int> validA = new List<int>(), validB = new List<int>(), validC = new List<int>();
		bool changed;
		do
		{
			changed = false;
			for (int index = 0; index < target.Length; index += 3)
			{
				List<int> a = choices[target[index]], b = choices[target[index + 1]], c = choices[target[index + 2]];
				validA.Clear(); validB.Clear(); validC.Clear();
				foreach (int x in a)
					foreach (int y in b)
						foreach (int z in c)
							if (faces.Contains(Face(x, y, z))) { validA.Add(x); validB.Add(y); validC.Add(z); }
				changed |= a.RemoveAll(vertex => !validA.Contains(vertex)) > 0;
				changed |= b.RemoveAll(vertex => !validB.Contains(vertex)) > 0;
				changed |= c.RemoveAll(vertex => !validC.Contains(vertex)) > 0;
				if (a.Count == 0 || b.Count == 0 || c.Count == 0) throw new InvalidOperationException("一致する面の接続が見つかりません。");
			}
		} while (changed);
	}

	private static bool EquivalentDeformation(Mesh mesh, int a, int b)
	{
		Vector3[] positions = new Vector3[mesh.vertexCount], normals = new Vector3[mesh.vertexCount], tangents = new Vector3[mesh.vertexCount];
		for (int shape = 0; shape < mesh.blendShapeCount; shape++)
			for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
			{
				mesh.GetBlendShapeFrameVertices(shape, frame, positions, normals, tangents);
				if ((positions[a] - positions[b]).sqrMagnitude > m_Tolerance * m_Tolerance ||
					(normals[a] - normals[b]).sqrMagnitude > m_Tolerance * m_Tolerance ||
					(tangents[a] - tangents[b]).sqrMagnitude > m_Tolerance * m_Tolerance) return false;
			}
		return true;
	}

	private static Vector3Int Bucket(Vector3 position) => new Vector3Int(
		Mathf.FloorToInt(position.x / m_Tolerance), Mathf.FloorToInt(position.y / m_Tolerance), Mathf.FloorToInt(position.z / m_Tolerance));

	private static void ValidateTriangles(Mesh target, Mesh source, int[] map, int[] representatives)
	{
		if (target.subMeshCount != source.subMeshCount) throw new InvalidOperationException("サブメッシュの数が一致しません。");
		for (int subMesh = 0; subMesh < source.subMeshCount; subMesh++)
		{
			Dictionary<Vector3Int, int> faces = new Dictionary<Vector3Int, int>();
			int[] sourceIndices = source.GetTriangles(subMesh);
			for (int index = 0; index < sourceIndices.Length; index += 3)
			{
				Vector3Int face = Face(representatives[sourceIndices[index]], representatives[sourceIndices[index + 1]], representatives[sourceIndices[index + 2]]);
				faces.TryGetValue(face, out int count); faces[face] = count + 1;
			}
			int[] targetIndices = target.GetTriangles(subMesh);
			if (targetIndices.Length != sourceIndices.Length) throw new InvalidOperationException("面の数が一致しません。");
			for (int index = 0; index < targetIndices.Length; index += 3)
			{
				Vector3Int face = Face(representatives[map[targetIndices[index]]], representatives[map[targetIndices[index + 1]]], representatives[map[targetIndices[index + 2]]]);
				if (!faces.TryGetValue(face, out int count) || count == 0) throw new InvalidOperationException("対応する面の接続または向きが一致しません。");
				faces[face] = count - 1;
			}
		}
	}

	private static Vector3Int Face(int a, int b, int c)
	{
		if (a <= b && a <= c) return new Vector3Int(a, b, c);
		return b <= a && b <= c ? new Vector3Int(b, c, a) : new Vector3Int(c, a, b);
	}

	[MenuItem("Tools/Animation/Check Tentacle Vertex Mapping")]
	public static void CheckSources()
	{
		try
		{
			Mesh target = AssetDatabase.LoadAllAssetsAtPath("Assets/Models/Tentacle/SpecilMove_Tentacl_Standby.fbx").OfType<Mesh>().Single();
			foreach (string direction in new[] { "Forward", "Successor", "Left", "Right" })
			{
				Mesh source = AssetDatabase.LoadAllAssetsAtPath($"Assets/Models/Tentacle/SpecilMove_Tentacl_{direction}_Standby.fbx").OfType<Mesh>().Single();
				int[] map = Build(target, source);
				Debug.Log($"TENTACLE_VERTEX_MAP: {direction}, target={map.Length}, source={map.Distinct().Count()}");
			}
			Directory.CreateDirectory("Logs"); File.WriteAllText("Logs/TentacleVertexMapResult.txt", "PASSED");
		}
		catch (Exception exception)
		{
			Directory.CreateDirectory("Logs"); File.WriteAllText("Logs/TentacleVertexMapResult.txt", exception.ToString()); Debug.LogException(exception);
		}
	}
}
