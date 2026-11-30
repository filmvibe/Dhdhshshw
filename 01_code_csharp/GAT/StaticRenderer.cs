using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public class StaticRenderer : MonoBehaviour
	{
		private struct AtlasRegionLayout
		{
			public int columns;

			public int textureResolution;

			public int width;

			public int height;
		}

		private class TemplateRenderInfo
		{
			public BuildPart template;

			public int templateIndex;

			public Mesh mesh;

			public Texture sourceTexture;

			public int textureResolution;

			public Vector3[] vertices = Array.Empty<Vector3>();

			public Vector3[] normals = Array.Empty<Vector3>();

			public Vector2[] remappedUvs = Array.Empty<Vector2>();

			public int[] indices = Array.Empty<int>();

			public Bounds localBounds;

			public RectInt atlasPixels;

			public bool isValid;

			public string invalidReason;
		}

		private class Chunk
		{
			public Vector3Int coord;

			public int id;

			public Bounds bounds = new Bounds(Vector3.zero, Vector3.zero);

			public bool dirty = true;

			public PackedVertex[] cachedVertices;

			public int[] cachedIndices;

			public List<Entry> entries = new List<Entry>();
		}

		private struct Entry
		{
			public int templateIndex;

			public int meshIndex;

			public Matrix4x4 matrix;

			public int id;
		}

		[SerializeField]
		private float chunkSize = 16f;

		[SerializeField]
		private Material renderMaterial;

		[SerializeField]
		private ComputeShader atlasCopyComputeShader;

		[SerializeField]
		private bool generateTextureAtlas = true;

		[SerializeField]
		[Range(1f, 4096f)]
		private int meshTextureResolution = 512;

		[SerializeField]
		private bool highQualityShadows;

		[SerializeField]
		private Light directionalLight;

		[Header("Debug")]
		[SerializeField]
		private bool showShadowRays;

		private GraphicsBuffer vertexBuffer;

		private GraphicsBuffer indicesBuffer;

		private const int maxVertices = 100000;

		private const int vertexStride = 32;

		private const int atlasCopyThreadGroupSize = 8;

		private const int maxMeshTextureResolution = 4096;

		private const float uvRangeEpsilon = 0.001f;

		private Dictionary<Vector3Int, Chunk> chunks = new Dictionary<Vector3Int, Chunk>();

		private Dictionary<int, Chunk> idToChunk = new Dictionary<int, Chunk>();

		private List<TemplateRenderInfo> validTemplateRenderInfos = new List<TemplateRenderInfo>();

		private readonly List<Chunk> _toRenderScratch = new List<Chunk>();

		private readonly Plane[] _mainFrustumPlanesScratch = new Plane[4];

		private int nextId = 1;

		private int nextChunkId = 1;

		private int lastFrameChunkHash;

		private float sqMaxShadowDistance;

		private List<TemplateRenderInfo>[] templateRenderInfos = Array.Empty<List<TemplateRenderInfo>>();

		private RenderTexture atlasRenderTexture;

		private Texture2D compressedAtlasTexture;

		private int atlasCopyKernel = -1;

		private int atlasCopyQueueIndex;

		private int atlasSize;

		private bool atlasInitAttempted;

		private bool atlasInitSucceeded;

		private bool atlasCompressionRequested;

		private bool atlasCompressionFinished;

		private int smallTextureResolution;

		public bool SupportsRigidTransformPreviews => !generateTextureAtlas;

		private void OnDrawGizmos()
		{
			if (!showShadowRays)
			{
				return;
			}
			Gizmos.color = Color.grey;
			foreach (KeyValuePair<Vector3Int, Chunk> chunk in chunks)
			{
				Chunk value = chunk.Value;
				Gizmos.DrawWireCube(value.bounds.center, value.bounds.size);
			}
		}

		private void Awake()
		{
			vertexBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 100000, 32);
			indicesBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 300000, 4);
			RefreshShadowParameters();
			if (renderMaterial != null)
			{
				renderMaterial.EnableKeyword("_USE_STRUCTURED_BUFFERS");
			}
		}

		private void Start()
		{
			EnsureAtlasInitialized();
		}

		private void RefreshShadowParameters()
		{
			sqMaxShadowDistance = GetURPMaxShadowDistance();
			sqMaxShadowDistance *= sqMaxShadowDistance;
		}

		private void OnDestroy()
		{
			vertexBuffer?.Dispose();
			vertexBuffer = null;
			indicesBuffer?.Dispose();
			indicesBuffer = null;
			if (atlasRenderTexture != null)
			{
				atlasRenderTexture.Release();
				UnityEngine.Object.Destroy(atlasRenderTexture);
				atlasRenderTexture = null;
			}
			if (compressedAtlasTexture != null)
			{
				UnityEngine.Object.Destroy(compressedAtlasTexture);
				compressedAtlasTexture = null;
			}
		}

		private float GetURPMaxShadowDistance()
		{
			if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset obj))
			{
				return QualitySettings.shadowDistance;
			}
			FieldInfo field = typeof(UniversalRenderPipelineAsset).GetField("m_ShadowDistance", BindingFlags.Instance | BindingFlags.NonPublic);
			if (field != null)
			{
				return (float)field.GetValue(obj);
			}
			return QualitySettings.shadowDistance;
		}

		public int AddMesh(int templateIndex, int meshIndex, Matrix4x4 matrix)
		{
			if (!EnsureAtlasInitialized())
			{
				return -1;
			}
			if (templateIndex < 0 || templateIndex >= templateRenderInfos.Length)
			{
				Debug.LogError($"[StaticRenderer] AddMesh: template index {templateIndex} is out of range.");
				return -1;
			}
			List<TemplateRenderInfo> list = templateRenderInfos[templateIndex];
			if (list == null || meshIndex < 0 || meshIndex >= list.Count)
			{
				Debug.LogError($"[StaticRenderer] AddMesh: mesh index {meshIndex} is out of range for template {templateIndex}.");
				return -1;
			}
			TemplateRenderInfo templateRenderInfo = list[meshIndex];
			Mesh mesh = templateRenderInfo?.mesh;
			if (templateRenderInfo == null || !templateRenderInfo.isValid || mesh == null || !mesh.isReadable)
			{
				return -1;
			}
			Vector3 position = new Vector3(matrix.m03, matrix.m13, matrix.m23);
			Vector3Int vector3Int = CalculateChunkCoord(position);
			if (!chunks.TryGetValue(vector3Int, out var value))
			{
				value = new Chunk
				{
					coord = vector3Int,
					id = nextChunkId++
				};
				chunks[vector3Int] = value;
			}
			int num = nextId++;
			Entry item = new Entry
			{
				templateIndex = templateIndex,
				meshIndex = meshIndex,
				matrix = matrix,
				id = num
			};
			value.entries.Add(item);
			value.dirty = true;
			idToChunk[num] = value;
			Bounds transformedBounds = GetTransformedBounds(templateRenderInfo.localBounds, matrix);
			if (value.entries.Count == 1)
			{
				value.bounds = transformedBounds;
			}
			else
			{
				value.bounds.Encapsulate(transformedBounds);
			}
			return num;
		}

		public void RemoveMesh(int id)
		{
			if (!idToChunk.TryGetValue(id, out var value))
			{
				return;
			}
			bool flag = false;
			for (int num = value.entries.Count - 1; num >= 0; num--)
			{
				if (value.entries[num].id == id)
				{
					value.entries.RemoveAt(num);
					flag = true;
					break;
				}
			}
			if (flag)
			{
				value.dirty = true;
				idToChunk.Remove(id);
				if (value.entries.Count == 0)
				{
					chunks.Remove(value.coord);
				}
			}
		}

		private void LateUpdate()
		{
			if (!EnsureAtlasInitialized() || Camera.main == null || renderMaterial == null)
			{
				return;
			}
			ProcessOneAtlasCopyPerFrame();
			Vector3 position = Camera.main.transform.position;
			Camera.main.transform.position -= Camera.main.transform.forward * chunkSize;
			Plane[] array = GeometryUtility.CalculateFrustumPlanes(Camera.main);
			Camera.main.transform.position = position;
			bool flag = highQualityShadows && directionalLight != null && directionalLight.type == LightType.Directional && directionalLight.enabled;
			Shader.SetGlobalVector(Constants.mainLightForwardID, directionalLight ? directionalLight.transform.forward : Vector3.down);
			_mainFrustumPlanesScratch[0] = array[0];
			_mainFrustumPlanesScratch[1] = array[1];
			_mainFrustumPlanesScratch[2] = array[2];
			_mainFrustumPlanesScratch[3] = array[3];
			_toRenderScratch.Clear();
			foreach (KeyValuePair<Vector3Int, Chunk> chunk in chunks)
			{
				Chunk value = chunk.Value;
				if (GeometryUtility.TestPlanesAABB(_mainFrustumPlanesScratch, value.bounds))
				{
					_toRenderScratch.Add(value);
				}
				else
				{
					if (!flag)
					{
						continue;
					}
					if (RayIntersectsFrustumForShadows(value.bounds.center, directionalLight.transform.forward, _mainFrustumPlanesScratch, Camera.main.transform.position))
					{
						_toRenderScratch.Add(value);
						if (showShadowRays)
						{
							Debug.DrawLine(value.bounds.center, value.bounds.center + directionalLight.transform.forward * 100f, Color.yellow, Time.deltaTime);
						}
					}
					else if (showShadowRays)
					{
						Debug.DrawLine(value.bounds.center, value.bounds.center + directionalLight.transform.forward * 100f, Color.red, Time.deltaTime);
					}
				}
			}
			if (_toRenderScratch.Count == 0)
			{
				return;
			}
			_toRenderScratch.Sort((Chunk a, Chunk b) => a.id.CompareTo(b.id));
			bool flag2 = false;
			int num = 0;
			int num2 = 0;
			foreach (Chunk item in _toRenderScratch)
			{
				if (item.dirty)
				{
					RebuildChunk(item);
					flag2 = true;
				}
				int num3 = num;
				PackedVertex[] cachedVertices = item.cachedVertices;
				num = num3 + ((cachedVertices != null) ? cachedVertices.Length : 0);
				int num4 = num2;
				int[] cachedIndices = item.cachedIndices;
				num2 = num4 + ((cachedIndices != null) ? cachedIndices.Length : 0);
			}
			if (num2 == 0)
			{
				return;
			}
			int num5 = _toRenderScratch.Count;
			foreach (Chunk item2 in _toRenderScratch)
			{
				num5 = (num5 * 397) ^ item2.id;
			}
			if (flag2 || num5 != lastFrameChunkHash)
			{
				ResizeBuffer(ref vertexBuffer, num, 32);
				ResizeBuffer(ref indicesBuffer, num2, 4);
				PackedVertex[] array2 = new PackedVertex[num];
				int[] array3 = new int[num2];
				int num6 = 0;
				int num7 = 0;
				foreach (Chunk item3 in _toRenderScratch)
				{
					PackedVertex[] cachedVertices2 = item3.cachedVertices;
					int[] cachedIndices2 = item3.cachedIndices;
					if (cachedVertices2 != null && cachedVertices2.Length != 0)
					{
						Array.Copy(cachedVertices2, 0, array2, num6, cachedVertices2.Length);
						for (int num8 = 0; num8 < cachedIndices2.Length; num8++)
						{
							array3[num7 + num8] = cachedIndices2[num8] + num6;
						}
						num6 += cachedVertices2.Length;
						num7 += cachedIndices2.Length;
					}
				}
				vertexBuffer.SetData(array2);
				indicesBuffer.SetData(array3);
				renderMaterial.SetBuffer(Constants.verticesID, vertexBuffer);
				renderMaterial.SetBuffer(Constants.trianglesID, indicesBuffer);
				lastFrameChunkHash = num5;
			}
			RenderParams rparams = new RenderParams(renderMaterial);
			rparams.worldBounds = new Bounds(Camera.main.transform.position, Vector3.one * 100000f);
			rparams.shadowCastingMode = ShadowCastingMode.On;
			Graphics.RenderPrimitives(in rparams, MeshTopology.Triangles, num2);
		}

		private bool RayIntersectsFrustumForShadows(Vector3 origin, Vector3 dir, Plane[] frustumPlanes, Vector3 cameraPosition)
		{
			for (int i = 0; i < frustumPlanes.Length; i++)
			{
				Plane plane = frustumPlanes[i];
				if (!plane.Raycast(new Ray(origin, dir), out var enter))
				{
					continue;
				}
				enter += 0.2f;
				Vector3 vector = origin + dir * enter;
				if (Vector3.SqrMagnitude(vector - cameraPosition) > sqMaxShadowDistance)
				{
					continue;
				}
				bool flag = true;
				for (int j = 0; j < frustumPlanes.Length; j++)
				{
					if (i != j)
					{
						Plane plane2 = frustumPlanes[j];
						if (!plane2.GetSide(vector))
						{
							flag = false;
							break;
						}
					}
				}
				if (flag)
				{
					return true;
				}
			}
			return false;
		}

		private void ResizeBuffer(ref GraphicsBuffer buffer, int neededCount, int stride)
		{
			if (buffer == null || neededCount > buffer.count)
			{
				buffer?.Dispose();
				int value = Mathf.Max(neededCount, 100000);
				value = Mathf.NextPowerOfTwo(value);
				buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, value, stride);
			}
		}

		private bool EnsureAtlasInitialized()
		{
			if (atlasInitSucceeded)
			{
				return true;
			}
			if (atlasInitAttempted)
			{
				return false;
			}
			atlasInitAttempted = true;
			atlasInitSucceeded = InitializeAtlas();
			return atlasInitSucceeded;
		}

		private bool InitializeAtlas()
		{
			if (generateTextureAtlas && atlasCopyComputeShader == null)
			{
				Debug.LogError("[StaticRenderer] Atlas copy compute shader is not assigned.");
				return false;
			}
			if (World.buildPartManager == null)
			{
				Debug.LogError("[StaticRenderer] BuildPartManager is not available for atlas initialization.");
				return false;
			}
			if (generateTextureAtlas)
			{
				meshTextureResolution = Mathf.Clamp(meshTextureResolution, 1, 4096);
				if (meshTextureResolution < 2 || !IsPowerOfTwo(meshTextureResolution))
				{
					Debug.LogError($"[StaticRenderer] meshTextureResolution must be a power of two of at least 2; received {meshTextureResolution}.");
					return false;
				}
				smallTextureResolution = meshTextureResolution / 2;
			}
			IReadOnlyList<BuildPart> buildPartTemplates = World.buildPartManager.BuildPartTemplates;
			if (buildPartTemplates == null || buildPartTemplates.Count == 0)
			{
				Debug.LogError("[StaticRenderer] BuildPartManager has no templates to atlas.");
				return false;
			}
			templateRenderInfos = new List<TemplateRenderInfo>[buildPartTemplates.Count];
			validTemplateRenderInfos.Clear();
			for (int i = 0; i < buildPartTemplates.Count; i++)
			{
				BuildPart buildPart = buildPartTemplates[i];
				if (buildPart != null && buildPart.rigidTransformPrefab != null && generateTextureAtlas)
				{
					templateRenderInfos[i] = new List<TemplateRenderInfo>();
					continue;
				}
				List<TemplateRenderInfo> list = new List<TemplateRenderInfo>((buildPart != null) ? buildPart.MeshMaterialCount : 0);
				for (int j = 0; j < ((buildPart != null) ? buildPart.MeshMaterialCount : 0); j++)
				{
					TemplateRenderInfo templateRenderInfo = CreateTemplateRenderInfo(buildPart, i, j);
					list.Add(templateRenderInfo);
					if (templateRenderInfo.isValid)
					{
						validTemplateRenderInfos.Add(templateRenderInfo);
					}
				}
				templateRenderInfos[i] = list;
			}
			if (validTemplateRenderInfos.Count == 0)
			{
				Debug.LogError("[StaticRenderer] No valid build-part templates were eligible for atlas rendering.");
				return false;
			}
			if (!generateTextureAtlas)
			{
				Debug.Log($"[StaticRenderer] Initialized textureless rendering with {validTemplateRenderInfos.Count} mesh/material pairs.");
				return true;
			}
			if (!TryBuildAtlasLayout())
			{
				return false;
			}
			CreateAtlasRenderTexture(atlasSize);
			atlasCopyKernel = atlasCopyComputeShader.FindKernel("CopyTextureToAtlas");
			for (int k = 0; k < validTemplateRenderInfos.Count; k++)
			{
				TemplateRenderInfo templateRenderInfo2 = validTemplateRenderInfos[k];
				templateRenderInfo2.remappedUvs = RemapUvsToAtlas(templateRenderInfo2.mesh, templateRenderInfo2.atlasPixels, templateRenderInfo2.templateIndex);
				if (templateRenderInfo2.remappedUvs.Length != templateRenderInfo2.vertices.Length)
				{
					Debug.LogError("[StaticRenderer] Template '" + templateRenderInfo2.template.name + "' failed UV remapping.");
					return false;
				}
			}
			AssignAtlasTexture(atlasRenderTexture);
			atlasCopyQueueIndex = 0;
			atlasCompressionRequested = false;
			atlasCompressionFinished = false;
			Debug.Log($"[StaticRenderer] Atlas initialized with {validTemplateRenderInfos.Count} mesh/material pairs at {atlasSize}x{atlasSize} using {smallTextureResolution}px and {meshTextureResolution}px source textures.");
			return true;
		}

		private TemplateRenderInfo CreateTemplateRenderInfo(BuildPart template, int templateIndex, int meshIndex)
		{
			TemplateRenderInfo templateRenderInfo = new TemplateRenderInfo
			{
				template = template,
				templateIndex = templateIndex,
				isValid = false
			};
			if (template == null)
			{
				templateRenderInfo.invalidReason = "Template is null.";
				Debug.LogError($"[StaticRenderer] BuildPart template at index {templateIndex} is null.");
				return templateRenderInfo;
			}
			Mesh mesh = template.GetMesh(meshIndex);
			Material material = template.GetMaterial(meshIndex);
			if (mesh == null || !mesh.isReadable)
			{
				templateRenderInfo.invalidReason = "Template mesh is null or not readable.";
				Debug.LogError($"[StaticRenderer] Template '{template.name}' mesh slot {meshIndex} has no readable mesh and will be excluded from atlas rendering.");
				return templateRenderInfo;
			}
			if (generateTextureAtlas && material == null)
			{
				templateRenderInfo.invalidReason = "Template material is null.";
				Debug.LogError($"[StaticRenderer] Template '{template.name}' mesh slot {meshIndex} has no material and will be excluded from atlas rendering.");
				return templateRenderInfo;
			}
			Texture texture = (generateTextureAtlas ? GetMainTexture(material) : null);
			if (generateTextureAtlas && texture == null)
			{
				templateRenderInfo.invalidReason = "Template material has no main texture.";
				Debug.LogError($"[StaticRenderer] Template '{template.name}' mesh slot {meshIndex} material has no _BaseMap/_MainTex texture and will be excluded from atlas rendering.");
				return templateRenderInfo;
			}
			if (generateTextureAtlas && (texture.width != meshTextureResolution || texture.height != meshTextureResolution || texture.width != texture.height) && (texture.width != smallTextureResolution || texture.height != smallTextureResolution || texture.width != texture.height))
			{
				templateRenderInfo.invalidReason = "Texture resolution mismatch.";
				Debug.LogError($"[StaticRenderer] Template '{template.name}' texture '{texture.name}' must be square {smallTextureResolution}x{smallTextureResolution} or {meshTextureResolution}x{meshTextureResolution} and will be excluded.");
				return templateRenderInfo;
			}
			if (generateTextureAtlas && !AreUvsValid(mesh.uv, templateIndex))
			{
				templateRenderInfo.invalidReason = "Mesh UVs are out of range.";
				return templateRenderInfo;
			}
			templateRenderInfo.mesh = mesh;
			templateRenderInfo.sourceTexture = texture;
			templateRenderInfo.textureResolution = (generateTextureAtlas ? texture.width : 0);
			templateRenderInfo.vertices = mesh.vertices;
			templateRenderInfo.normals = mesh.normals;
			templateRenderInfo.indices = mesh.triangles;
			templateRenderInfo.localBounds = mesh.bounds;
			templateRenderInfo.remappedUvs = (generateTextureAtlas ? Array.Empty<Vector2>() : mesh.uv);
			templateRenderInfo.isValid = true;
			return templateRenderInfo;
		}

		private bool TryBuildAtlasLayout()
		{
			List<TemplateRenderInfo> list = new List<TemplateRenderInfo>();
			List<TemplateRenderInfo> list2 = new List<TemplateRenderInfo>();
			for (int i = 0; i < validTemplateRenderInfos.Count; i++)
			{
				TemplateRenderInfo templateRenderInfo = validTemplateRenderInfos[i];
				if (templateRenderInfo.textureResolution == meshTextureResolution)
				{
					list.Add(templateRenderInfo);
				}
				else if (templateRenderInfo.textureResolution == smallTextureResolution)
				{
					list2.Add(templateRenderInfo);
				}
			}
			if (list.Count == 0 || list2.Count == 0)
			{
				List<TemplateRenderInfo> list3 = ((list.Count > 0) ? list : list2);
				int textureResolution = ((list.Count > 0) ? meshTextureResolution : smallTextureResolution);
				AtlasRegionLayout region = CreateSquareRegionLayout(list3.Count, textureResolution);
				atlasSize = region.width;
				if (atlasSize > SystemInfo.maxTextureSize)
				{
					Debug.LogError($"[StaticRenderer] Atlas size {atlasSize} exceeds system max texture size {SystemInfo.maxTextureSize}.");
					return false;
				}
				AssignAtlasTiles(list3, region, 0, 0);
				return true;
			}
			if (!TryFindMixedAtlasLayout(list.Count, list2.Count, out var largeRegion, out var smallRegion))
			{
				Debug.LogError($"[StaticRenderer] Could not fit {list.Count} {meshTextureResolution}px textures and {list2.Count} {smallTextureResolution}px textures within the system max texture size of {SystemInfo.maxTextureSize}px.");
				return false;
			}
			AssignAtlasTiles(list, largeRegion, 0, 0);
			AssignAtlasTiles(list2, smallRegion, atlasSize - smallRegion.width, atlasSize - smallRegion.height);
			return true;
		}

		private AtlasRegionLayout CreateSquareRegionLayout(int count, int textureResolution)
		{
			int num = Mathf.NextPowerOfTwo(Mathf.CeilToInt(Mathf.Sqrt(count)));
			return new AtlasRegionLayout
			{
				columns = num,
				textureResolution = textureResolution,
				width = num * textureResolution,
				height = num * textureResolution
			};
		}

		private bool TryFindMixedAtlasLayout(int largeCount, int smallCount, out AtlasRegionLayout largeRegion, out AtlasRegionLayout smallRegion)
		{
			largeRegion = default;
			smallRegion = default;
			atlasSize = Mathf.NextPowerOfTwo(meshTextureResolution);
			int maxTextureSize = SystemInfo.maxTextureSize;
			while (atlasSize <= maxTextureSize)
			{
				long num = long.MaxValue;
				bool flag = false;
				int num2 = Mathf.Min(largeCount, atlasSize / meshTextureResolution);
				int num3 = Mathf.Min(smallCount, atlasSize / smallTextureResolution);
				for (int i = 1; i <= num2; i++)
				{
					long num4 = (long)DivideRoundUp(largeCount, i) * (long)meshTextureResolution;
					if (num4 > atlasSize)
					{
						continue;
					}
					int num5 = i * meshTextureResolution;
					for (int j = 1; j <= num3; j++)
					{
						long num6 = (long)DivideRoundUp(smallCount, j) * (long)smallTextureResolution;
						if (num6 > atlasSize)
						{
							continue;
						}
						int num7 = j * smallTextureResolution;
						int num8 = atlasSize - num7;
						int num9 = atlasSize - (int)num6;
						if (num5 <= num8 || num4 <= num9)
						{
							long num10 = num5 * num4 + num7 * num6;
							if (num10 < num)
							{
								num = num10;
								largeRegion = new AtlasRegionLayout
								{
									columns = i,
									textureResolution = meshTextureResolution,
									width = num5,
									height = (int)num4
								};
								smallRegion = new AtlasRegionLayout
								{
									columns = j,
									textureResolution = smallTextureResolution,
									width = num7,
									height = (int)num6
								};
								flag = true;
							}
						}
					}
				}
				if (flag)
				{
					return true;
				}
				if (atlasSize > maxTextureSize / 2)
				{
					break;
				}
				atlasSize *= 2;
			}
			return false;
		}

		private void AssignAtlasTiles(List<TemplateRenderInfo> infos, AtlasRegionLayout region, int originX, int originY)
		{
			for (int i = 0; i < infos.Count; i++)
			{
				int num = i % region.columns;
				int num2 = i / region.columns;
				infos[i].atlasPixels = new RectInt(originX + num * region.textureResolution, originY + num2 * region.textureResolution, region.textureResolution, region.textureResolution);
			}
		}

		private int DivideRoundUp(int value, int divisor)
		{
			return (value - 1) / divisor + 1;
		}

		private bool IsPowerOfTwo(int value)
		{
			if (value > 0)
			{
				return (value & (value - 1)) == 0;
			}
			return false;
		}

		private bool AreUvsValid(Vector2[] uvs, int templateIndex)
		{
			for (int i = 0; i < uvs.Length; i++)
			{
				Vector2 vector = uvs[i];
				if (vector.x < -0.001f || vector.x > 1.001f || vector.y < -0.001f || vector.y > 1.001f)
				{
					Debug.LogError($"[StaticRenderer] Template index {templateIndex} has an out-of-range UV at vertex {i}; atlas remap aborted.");
					return false;
				}
			}
			return true;
		}

		private Vector2[] RemapUvsToAtlas(Mesh mesh, RectInt atlasRect, int templateIndex)
		{
			Vector3[] vertices = mesh.vertices;
			Vector2[] uv = mesh.uv;
			Vector2[] array = new Vector2[vertices.Length];
			float a = ((float)atlasRect.x + 0.5f) / (float)atlasSize;
			float b = ((float)(atlasRect.x + atlasRect.width) - 0.5f) / (float)atlasSize;
			float a2 = ((float)atlasRect.y + 0.5f) / (float)atlasSize;
			float b2 = ((float)(atlasRect.y + atlasRect.height) - 0.5f) / (float)atlasSize;
			for (int i = 0; i < vertices.Length; i++)
			{
				Vector2 vector = ((i < uv.Length) ? uv[i] : Vector2.zero);
				if (vector.x < -0.001f || vector.x > 1.001f || vector.y < -0.001f || vector.y > 1.001f)
				{
					Debug.LogError($"[StaticRenderer] Template index {templateIndex} has an out-of-range UV at vertex {i}; atlas remap aborted.");
					return Array.Empty<Vector2>();
				}
				array[i] = new Vector2(Mathf.Lerp(a, b, Mathf.Clamp01(vector.x)), Mathf.Lerp(a2, b2, Mathf.Clamp01(vector.y)));
			}
			return array;
		}

		private void CreateAtlasRenderTexture(int size)
		{
			if (atlasRenderTexture != null)
			{
				atlasRenderTexture.Release();
				UnityEngine.Object.Destroy(atlasRenderTexture);
			}
			RenderTextureDescriptor renderTextureDescriptor = new RenderTextureDescriptor(size, size, RenderTextureFormat.ARGB32, 0);
			renderTextureDescriptor.enableRandomWrite = true;
			renderTextureDescriptor.sRGB = false;
			renderTextureDescriptor.useMipMap = false;
			renderTextureDescriptor.autoGenerateMips = false;
			RenderTextureDescriptor desc = renderTextureDescriptor;
			atlasRenderTexture = new RenderTexture(desc)
			{
				name = "StaticRenderer_Atlas",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp
			};
			atlasRenderTexture.Create();
			RenderTexture active = RenderTexture.active;
			RenderTexture.active = atlasRenderTexture;
			GL.Clear(clearDepth: false, clearColor: true, Color.black);
			RenderTexture.active = active;
		}

		private void AssignAtlasTexture(Texture texture)
		{
			renderMaterial.mainTexture = texture;
			renderMaterial.mainTextureOffset = Vector2.zero;
			renderMaterial.mainTextureScale = Vector2.one;
			if (renderMaterial.HasProperty("_BaseMap"))
			{
				renderMaterial.SetTexture(Constants.baseMapID, texture);
				renderMaterial.SetTextureOffset(Constants.baseMapID, Vector2.zero);
				renderMaterial.SetTextureScale(Constants.baseMapID, Vector2.one);
			}
			if (renderMaterial.HasProperty("_MainTex"))
			{
				renderMaterial.SetTexture(Constants.mainTexID, texture);
				renderMaterial.SetTextureOffset(Constants.mainTexID, Vector2.zero);
				renderMaterial.SetTextureScale(Constants.mainTexID, Vector2.one);
			}
		}

		private Texture GetMainTexture(Material mat)
		{
			if (mat == null)
			{
				return null;
			}
			string text = (mat.HasProperty("_BaseMap") ? "_BaseMap" : (mat.HasProperty("_MainTex") ? "_MainTex" : null));
			if (text == null)
			{
				return mat.mainTexture;
			}
			return mat.GetTexture(text);
		}

		private void ProcessOneAtlasCopyPerFrame()
		{
			if (generateTextureAtlas && !atlasCompressionFinished && !(atlasRenderTexture == null) && atlasCopyKernel >= 0)
			{
				if (atlasCopyQueueIndex < validTemplateRenderInfos.Count)
				{
					TemplateRenderInfo info = validTemplateRenderInfos[atlasCopyQueueIndex];
					atlasCopyQueueIndex++;
					DispatchAtlasCopy(info);
				}
				else if (!atlasCompressionRequested)
				{
					atlasCompressionRequested = true;
					AsyncGPUReadback.Request(atlasRenderTexture, 0, TextureFormat.RGBA32, OnAtlasReadbackCompleted);
				}
			}
		}

		private void DispatchAtlasCopy(TemplateRenderInfo info)
		{
			if (info != null && info.isValid && !(info.sourceTexture == null))
			{
				int textureResolution = info.textureResolution;
				atlasCopyComputeShader.SetInt(Constants.textureResolutionID, textureResolution);
				atlasCopyComputeShader.SetInts(Constants.atlasOriginID, info.atlasPixels.x, info.atlasPixels.y);
				atlasCopyComputeShader.SetTexture(atlasCopyKernel, Constants.atlasSourceTextureID, info.sourceTexture);
				atlasCopyComputeShader.SetTexture(atlasCopyKernel, Constants.atlasTargetTextureID, atlasRenderTexture);
				int num = Mathf.CeilToInt((float)textureResolution / 8f);
				atlasCopyComputeShader.Dispatch(atlasCopyKernel, num, num, 1);
			}
		}

		private void OnAtlasReadbackCompleted(AsyncGPUReadbackRequest request)
		{
			if (request.hasError)
			{
				Debug.LogError("[StaticRenderer] Atlas readback failed; keeping the render texture atlas uncompressed.");
				return;
			}
			if (compressedAtlasTexture != null)
			{
				UnityEngine.Object.Destroy(compressedAtlasTexture);
				compressedAtlasTexture = null;
			}
			compressedAtlasTexture = new Texture2D(atlasSize, atlasSize, TextureFormat.RGBA32, mipChain: true, linear: true)
			{
				name = "StaticRenderer_Atlas_Compressed",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp
			};
			compressedAtlasTexture.SetPixelData(request.GetData<Color32>(), 0);
			compressedAtlasTexture.Apply(updateMipmaps: true, makeNoLongerReadable: false);
			compressedAtlasTexture.Compress(highQuality: true);
			compressedAtlasTexture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
			AssignAtlasTexture(compressedAtlasTexture);
			atlasCompressionFinished = true;
			if (atlasRenderTexture != null)
			{
				atlasRenderTexture.Release();
				UnityEngine.Object.Destroy(atlasRenderTexture);
				atlasRenderTexture = null;
			}
			Debug.Log($"[StaticRenderer] Atlas copy finished and compressed to {compressedAtlasTexture.format}.");
		}

		private void RebuildChunk(Chunk chunk)
		{
			List<PackedVertex> list = new List<PackedVertex>();
			List<int> list2 = new List<int>();
			int num = 0;
			Vector3 vector = Vector3.positiveInfinity;
			Vector3 vector2 = Vector3.negativeInfinity;
			foreach (Entry entry in chunk.entries)
			{
				if (entry.templateIndex < 0 || entry.templateIndex >= templateRenderInfos.Length)
				{
					continue;
				}
				List<TemplateRenderInfo> list3 = templateRenderInfos[entry.templateIndex];
				if (list3 == null || entry.meshIndex < 0 || entry.meshIndex >= list3.Count)
				{
					continue;
				}
				TemplateRenderInfo templateRenderInfo = list3[entry.meshIndex];
				if (templateRenderInfo != null && templateRenderInfo.isValid)
				{
					Vector3[] vertices = templateRenderInfo.vertices;
					Vector3[] normals = templateRenderInfo.normals;
					Vector2[] remappedUvs = templateRenderInfo.remappedUvs;
					int[] indices = templateRenderInfo.indices;
					Matrix4x4 matrix = entry.matrix;
					Matrix4x4 transpose = matrix.inverse.transpose;
					for (int i = 0; i < vertices.Length; i++)
					{
						Vector3 vector3 = matrix.MultiplyPoint3x4(vertices[i]);
						Vector3 vector4 = ((i < normals.Length) ? normals[i] : Vector3.up);
						Vector3 normalized = transpose.MultiplyVector(vector4).normalized;
						Vector2 uvCoord = ((i < remappedUvs.Length) ? remappedUvs[i] : Vector2.zero);
						list.Add(new PackedVertex(vector3, normalized, uvCoord));
						vector = Vector3.Min(vector, vector3);
						vector2 = Vector3.Max(vector2, vector3);
					}
					for (int j = 0; j < indices.Length; j++)
					{
						list2.Add(indices[j] + num);
					}
					num += vertices.Length;
				}
			}
			chunk.cachedVertices = list.ToArray();
			chunk.cachedIndices = list2.ToArray();
			if (list.Count > 0)
			{
				Vector3 center = (vector + vector2) * 0.5f;
				Vector3 size = vector2 - vector;
				chunk.bounds = new Bounds(center, size);
			}
			else
			{
				chunk.bounds = default;
			}
			chunk.dirty = false;
		}

		private Vector3Int CalculateChunkCoord(Vector3 position)
		{
			return new Vector3Int(Mathf.FloorToInt(position.x / chunkSize), Mathf.FloorToInt(position.y / chunkSize), Mathf.FloorToInt(position.z / chunkSize));
		}

		private Bounds GetTransformedBounds(Bounds local, Matrix4x4 matrix)
		{
			Vector3 center = local.center;
			Vector3 extents = local.extents;
			Vector3[] array = new Vector3[8]
			{
				matrix.MultiplyPoint3x4(center + new Vector3(extents.x, extents.y, extents.z)),
				matrix.MultiplyPoint3x4(center + new Vector3(extents.x, extents.y, 0f - extents.z)),
				matrix.MultiplyPoint3x4(center + new Vector3(extents.x, 0f - extents.y, extents.z)),
				matrix.MultiplyPoint3x4(center + new Vector3(extents.x, 0f - extents.y, 0f - extents.z)),
				matrix.MultiplyPoint3x4(center + new Vector3(0f - extents.x, extents.y, extents.z)),
				matrix.MultiplyPoint3x4(center + new Vector3(0f - extents.x, extents.y, 0f - extents.z)),
				matrix.MultiplyPoint3x4(center + new Vector3(0f - extents.x, 0f - extents.y, extents.z)),
				matrix.MultiplyPoint3x4(center + new Vector3(0f - extents.x, 0f - extents.y, 0f - extents.z))
			};
			Vector3 vector = array[0];
			Vector3 vector2 = array[0];
			for (int i = 1; i < 8; i++)
			{
				vector = Vector3.Min(vector, array[i]);
				vector2 = Vector3.Max(vector2, array[i]);
			}
			return new Bounds((vector + vector2) * 0.5f, vector2 - vector);
		}
	}
}
