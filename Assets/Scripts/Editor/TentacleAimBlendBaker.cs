using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 元FBXを変更せず、中央と4方向の姿勢を同じ頂点配置へベイクします。
/// 生成クリップは全チャンネルを明示し、方向変更時の変形残りを防ぎます。
/// </summary>
public static class TentacleAimBlendBaker
{
	public sealed class Result
	{
		public Mesh Mesh { get; set; }
		public AnimationClip[] Clips { get; set; }
		public Bounds Bounds { get; set; }
		public Vector3[][][] Poses { get; set; }
	}

	public static string SourcePath(int direction, bool hasBall = false)
	{
		string[] suffixes = { "", "Forward_", "Successor_", "Left_", "Right_" };
		string possession = hasBall ? "Ball_" : "";
		return $"Assets/Models/Tentacle/SpecilMove_{possession}Tentacl_{suffixes[direction]}Standby.fbx";
	}

	public static Result Bake(bool hasBall = false)
	{
		Mesh[] sources = new Mesh[5];
		AnimationClip[] clips = new AnimationClip[5];
		int[][] maps = new int[5][];
		int[] counts = new int[5];
		int total = 0;
		for (int direction = 0; direction < sources.Length; direction++)
		{
			Object[] assets = AssetDatabase.LoadAllAssetsAtPath(SourcePath(direction, hasBall));
			sources[direction] = assets.OfType<Mesh>().Single();
			clips[direction] = assets.OfType<AnimationClip>().Single(clip => !clip.name.StartsWith("__preview__", StringComparison.Ordinal));
			maps[direction] = direction == 0 ? Enumerable.Range(0, sources[0].vertexCount).ToArray() : TentacleVertexMapBuilder.Build(sources[0], sources[direction]);
			counts[direction] = Mathf.Max(2, Mathf.RoundToInt(clips[direction].length * clips[direction].frameRate) + 1);
			total += counts[direction];
		}
		Result result = new Result { Mesh = Object.Instantiate(sources[0]), Clips = new AnimationClip[5], Poses = new Vector3[5][][] };
		string assetPrefix = hasBall ? "TentacleBallAimBlend" : "TentacleAimBlend";
		result.Mesh.name = assetPrefix + "Mesh";
		result.Mesh.ClearBlendShapes();
		try
		{
			Vector3[] basePositions = result.Mesh.vertices;
			Vector3[] baseNormals = result.Mesh.normals;
			Vector4[] baseTangents = result.Mesh.tangents;
			GameObject template = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath(0, hasBall));
			SkinnedMeshRenderer templateRenderer = template.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(item => item.sharedMesh == sources[0]);
			Matrix4x4 targetSpace = (template.transform.worldToLocalMatrix * templateRenderer.transform.localToWorldMatrix).inverse;
			Bounds bounds = default;
			string[] shapeNames = new string[total];
			int offset = 0;
			for (int direction = 0; direction < sources.Length; direction++)
			{
				GameObject model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath(direction, hasBall)));
				model.hideFlags = HideFlags.HideAndDontSave;
				Mesh baked = new Mesh();
				try
				{
					SkinnedMeshRenderer renderer = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(item => item.sharedMesh == sources[direction]);
					result.Poses[direction] = new Vector3[counts[direction]][];
					for (int frame = 0; frame < counts[direction]; frame++)
					{
						float time = clips[direction].length * frame / counts[direction];
						clips[direction].SampleAnimation(model, time);
						Normalize(renderer);
						renderer.BakeMesh(baked, false);
						Matrix4x4 transform = targetSpace * model.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
						Matrix4x4 normalTransform = transform.inverse.transpose;
						Vector3[] positions = baked.vertices, normals = baked.normals;
						Vector4[] tangents = baked.tangents;
						Vector3[] deltaPositions = new Vector3[basePositions.Length];
						Vector3[] deltaNormals = new Vector3[basePositions.Length];
						Vector3[] deltaTangents = new Vector3[basePositions.Length];
						Vector3[] pose = new Vector3[basePositions.Length];
						for (int vertex = 0; vertex < pose.Length; vertex++)
						{
							int source = maps[direction][vertex];
							pose[vertex] = transform.MultiplyPoint3x4(positions[source]);
							deltaPositions[vertex] = pose[vertex] - basePositions[vertex];
							if (normals.Length > source && baseNormals.Length > vertex) deltaNormals[vertex] = normalTransform.MultiplyVector(normals[source]).normalized - baseNormals[vertex];
							if (tangents.Length > source && baseTangents.Length > vertex) deltaTangents[vertex] = transform.MultiplyVector((Vector3)tangents[source]).normalized - (Vector3)baseTangents[vertex];
							if (direction == 0 && frame == 0 && vertex == 0) bounds = new Bounds(pose[vertex], Vector3.zero);
							else bounds.Encapsulate(pose[vertex]);
						}
						result.Poses[direction][frame] = pose;
						string name = $"AimBlend_{direction}_{frame:D3}";
						shapeNames[offset + frame] = name;
						result.Mesh.AddBlendShapeFrame(name, 100f, deltaPositions, deltaNormals, deltaTangents);
					}
				}
				finally { Object.DestroyImmediate(model); Object.DestroyImmediate(baked); }
				offset += counts[direction];
			}
			offset = 0;
			for (int direction = 0; direction < sources.Length; direction++)
			{
				result.Clips[direction] = CreateClip($"{assetPrefix}_{direction}", clips[direction], shapeNames, offset, counts[direction]);
				offset += counts[direction];
			}
			bounds.Expand(0.02f);
			result.Mesh.bounds = bounds;
			result.Bounds = bounds;
			return result;
		}
		catch
		{
			Destroy(result);
			throw;
		}
	}

	private static AnimationClip CreateClip(string name, AnimationClip source, string[] names, int offset, int count)
	{
		AnimationClip clip = new AnimationClip { name = name, frameRate = source.frameRate, wrapMode = WrapMode.Loop };
		string path = "Rig:Character_Model/Rig:Tentacl";
		for (int index = 0; index < names.Length; index++)
		{
			AnimationCurve curve;
			if (index < offset || index >= offset + count) curve = AnimationCurve.Constant(0f, source.length, 0f);
			else
			{
				int pose = index - offset;
				List<Keyframe> keys = new List<Keyframe>();
				for (int frame = 0; frame <= count; frame++)
				{
					if (frame == 0 || frame == count || Mathf.Abs(frame - pose) <= 1 || (pose == 0 && frame == count - 1))
						keys.Add(new Keyframe(source.length * frame / count, frame % count == pose ? 100f : 0f));
				}
				curve = new AnimationCurve(keys.ToArray());
				for (int key = 0; key < curve.length; key++)
				{
					AnimationUtility.SetKeyLeftTangentMode(curve, key, AnimationUtility.TangentMode.Linear);
					AnimationUtility.SetKeyRightTangentMode(curve, key, AnimationUtility.TangentMode.Linear);
				}
			}
			AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), "blendShape." + names[index]), curve);
		}
		AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), "m_Enabled"), AnimationCurve.Constant(0f, source.length, 1f));
		AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
		settings.loopTime = true;
		AnimationUtility.SetAnimationClipSettings(clip, settings);
		return clip;
	}

	public static void Normalize(SkinnedMeshRenderer renderer)
	{
		float total = 0f;
		for (int index = 0; index < renderer.sharedMesh.blendShapeCount; index++) total += renderer.GetBlendShapeWeight(index);
		if (total <= Mathf.Epsilon || Mathf.Approximately(total, 100f)) return;
		for (int index = 0; index < renderer.sharedMesh.blendShapeCount; index++) renderer.SetBlendShapeWeight(index, renderer.GetBlendShapeWeight(index) * 100f / total);
	}

	public static void Destroy(Result result)
	{
		if (result.Mesh != null && !AssetDatabase.Contains(result.Mesh)) Object.DestroyImmediate(result.Mesh);
		if (result.Clips == null) return;
		foreach (AnimationClip clip in result.Clips)
			if (clip != null && !AssetDatabase.Contains(clip)) Object.DestroyImmediate(clip);
	}
}
