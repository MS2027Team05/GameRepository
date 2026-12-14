using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 上段を前方向、下段を後方向とする9方向の比較画像を生成します。
/// </summary>
public static class TentacleAimBlendPreview
{
	public static void Write(TentacleAimBlendBaker.Result result, PlayerAnimationCatalog catalog,
		PlayerAnimationPlayback playback, TentacleMeshController controller, SkinnedMeshRenderer renderer, Mesh baked)
	{
		const int size = 256;
		Vector2[] inputs = { new Vector2(-1f, 1f).normalized, Vector2.up, new Vector2(1f, 1f).normalized,
			Vector2.left, Vector2.zero, Vector2.right,
			new Vector2(-1f, -1f).normalized, Vector2.down, new Vector2(1f, -1f).normalized };
		PreviewRenderUtility preview = new PreviewRenderUtility();
		Material material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
		Texture2D sheet = new Texture2D(size * 3, size * 3, TextureFormat.RGBA32, false);
		try
		{
			material.SetColor("_BaseColor", new Color(0.18f, 0.65f, 0.85f));
			material.SetFloat("_Smoothness", 0.3f);
			preview.camera.clearFlags = CameraClearFlags.SolidColor;
			preview.camera.backgroundColor = new Color(0.035f, 0.045f, 0.065f);
			preview.camera.nearClipPlane = 0.01f;
			preview.camera.farClipPlane = 100f;
			preview.camera.fieldOfView = 30f;
			Vector3 center = result.Bounds.center;
			preview.camera.transform.position = center + new Vector3(2f, 0.8f, -4f).normalized * result.Bounds.extents.magnitude * 3f;
			preview.camera.transform.LookAt(center);
			preview.lights[0].intensity = 1.3f;
			preview.lights[0].transform.rotation = Quaternion.Euler(35f, 30f, 0f);
			preview.lights[1].intensity = 0.8f;
			preview.lights[1].transform.rotation = Quaternion.Euler(340f, 218f, 177f);
			PlayerAnimationState state = new PlayerAnimationState { m_Animation = EPlayerAnimation.SpecialMoveStandby, m_Version = 1 };
			for (int index = 0; index < inputs.Length; index++)
			{
				playback.SetAimBlendInput(inputs[index]);
				playback.Evaluate(playback.Render(0, state, catalog, catalog.GetDuration(state.m_Animation) * 0.5d, true));
				controller.RefreshMesh(); renderer.BakeMesh(baked, false);
				preview.BeginPreview(new Rect(0f, 0f, size, size), GUIStyle.none);
				preview.DrawMesh(baked, Matrix4x4.identity, material, 0);
				preview.Render(true);
				Texture texture = preview.EndPreview();
				RenderTexture temporary = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32);
				RenderTexture previous = RenderTexture.active;
				Texture2D tile = new Texture2D(size, size, TextureFormat.RGBA32, false);
				try
				{
					Graphics.Blit(texture, temporary);
					RenderTexture.active = temporary;
					tile.ReadPixels(new Rect(0f, 0f, size, size), 0, 0); tile.Apply();
					sheet.SetPixels(index % 3 * size, (2 - index / 3) * size, size, size, tile.GetPixels());
				}
				finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(temporary); Object.DestroyImmediate(tile); }
			}
			sheet.Apply();
			Directory.CreateDirectory("Logs"); File.WriteAllBytes("Logs/TentacleAimBlendPreview.png", sheet.EncodeToPNG());
		}
		finally { preview.Cleanup(); Object.DestroyImmediate(material); Object.DestroyImmediate(sheet); }
	}
}
