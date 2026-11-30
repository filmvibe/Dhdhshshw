using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Box3d;
using Box3d.Hybrid;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace GAT
{
	public class Heightfield : MonoBehaviour, IWorldSerializationParticipant
	{
		private sealed class Box3dChunk
		{
			public int startX;

			public int startZ;

			public int width;

			public int depth;

			public HeightField heightField;

			public Body body;

			public Shape shape;

			public bool dirty = true;

			public NativeArray<float> heights;
		}

		public struct ChunkHeightRange
		{
			public float minHeight;

			public float maxHeight;
		}

		public struct HeightfieldJobData
		{
			[ReadOnly]
			public NativeArray<float> heights;

			public int mapWidth;

			public int mapDepth;

			public float heightScale;

			public byte GetHeight(int worldX, int worldZ)
			{
				int num = worldX - -2048;
				int num2 = worldZ - -2048;
				if ((uint)num >= (uint)mapWidth || (uint)num2 >= (uint)mapDepth)
				{
					return 0;
				}
				return WorldHeightToRawHeight(heights[num2 * mapWidth + num]);
			}

			public float GetScaledHeight(int worldX, int worldZ)
			{
				return (float)(int)GetHeight(worldX, worldZ) * heightScale;
			}

			public void GetCellCornerHeights(int worldX, int worldZ, out float hA, out float hB, out float hC, out float hD)
			{
				hA = GetScaledHeight(worldX, worldZ);
				hB = GetScaledHeight(worldX + 1, worldZ);
				hC = GetScaledHeight(worldX + 1, worldZ + 1);
				hD = GetScaledHeight(worldX, worldZ + 1);
			}
		}

		private struct HeightEdit
		{
			public int texX;

			public int texZ;

			public float height;
		}

		private struct EffectsEdit
		{
			public int texX;

			public int texZ;

			public float cullValue;

			public float maskValue;
		}

		private sealed class HeightfieldWorldSnapshot
		{
			public byte[] heights;

			public int effectsWidth;

			public int effectsDepth;

			public EffectsEdit[] effects;
		}

		[Range(4f, 6f)]
		[SerializeField]
		private int subdivisions = 4;

		[SerializeField]
		private Mesh centerMeshLowQuality;

		[SerializeField]
		private Mesh centerHighQualityMesh;

		[SerializeField]
		private Mesh centerRingHighQuality;

		[Range(0f, 6f)]
		[SerializeField]
		private int lodCount = 4;

		[SerializeField]
		private Mesh lodMesh;

		[SerializeField]
		private Material material;

		[SerializeField]
		private bool useHighQualityMeshes;

		[SerializeField]
		private ComputeShader collisionComputeShader;

		[SerializeField]
		private ComputeShader modifyComputeShader;

		private RenderTexture effectsTexture;

		private static readonly GraphicsFormat HeightfieldReadbackFormat = GraphicsFormat.R8_UNorm;

		private static readonly GraphicsFormat EffectsReadbackFormat = GraphicsFormat.R32G32_SFloat;

		private NativeArray<float> box3dHeightValues;

		private readonly Dictionary<int, Box3dChunk> box3dChunks = new Dictionary<int, Box3dChunk>();

		private int box3dChunkWidth;

		private int box3dChunkDepth;

		private int box3dChunkCountX;

		private int box3dChunkCountZ;

		private RenderTexture heightfieldTexture;

		private NativeArray<uint> flatStaging;

		private int mapWidth;

		private int mapDepth;

		private int collisionKernel;

		private int modifyKernel;

		private int copyKernel;

		private int copyEffectsKernel = -1;

		private bool uploadPending;

		private Material materialHighQuality;

		private ComputeBuffer editBuffer;

		private HeightEdit[] editArray = new HeightEdit[16];

		private ComputeBuffer copyBuffer;

		private int effectsModifyKernel;

		private EffectsEdit[] effectsEditArray = new EffectsEdit[16];

		private ComputeBuffer effectsEditBuffer;

		private readonly List<(int worldX, int worldZ, float cullValue, float maskValue)> pendingEffectsSets = new List<(int, int, float, float)>();

		private const float heightMultiplier = 0.5f;

		private const float heightScale = 0.5f;

		private int clearEffectsKernel = -1;

		private int uploadEffectsKernel;

		private const int EffectsEditThreadsPerGroup = 8;

		private const int MaxComputeDispatchGroups = 65535;

		private readonly Dictionary<uint, ChunkHeightRange> chunkHeightRanges = new Dictionary<uint, ChunkHeightRange>();

		private readonly List<(int worldX, int worldZ, byte height)> pendingHeightSets = new List<(int, int, byte)>();

		private int generatedReadbackVersion;

		private const string WorldSerializationSectionId = "heightfield";

		public int LodCount => lodCount;

		public RenderTexture EffectsTexture => effectsTexture;

		public RenderTexture HeightfieldTexture => heightfieldTexture;

		public int MapWidth => mapWidth;

		public int MapDepth => mapDepth;

		public float HeightfieldMaxY => 127.5f;

		public event Action OnAllTilesUploaded;

		public event Action<int2, byte> OnHeightfieldPointModified;

		public event Action<int2> OnEffectsTexturePixelChange;

		public static float RawHeightToWorldHeight(byte rawHeight)
		{
			return (float)(int)rawHeight * 0.5f;
		}

		public static byte WorldHeightToRawHeight(float worldHeight)
		{
			return (byte)Mathf.Clamp(Mathf.RoundToInt(worldHeight / 0.5f), 0, 255);
		}

		public void SetLodCount(int value)
		{
			lodCount = Mathf.Clamp(value, 0, 6);
		}

		private void Awake()
		{
			mapWidth = 4096;
			mapDepth = 4096;
			int num = 1 << subdivisions;
			box3dChunkWidth = mapWidth / num;
			box3dChunkDepth = mapDepth / num;
			box3dChunkCountX = num;
			box3dChunkCountZ = num;
			box3dHeightValues = new NativeArray<float>(mapWidth * mapDepth, Allocator.Persistent);
			flatStaging = new NativeArray<uint>((mapWidth * mapDepth + 3) / 4, Allocator.Persistent);
			copyBuffer = new ComputeBuffer((mapWidth * mapDepth + 3) / 4, 4, ComputeBufferType.Raw);
			GraphicsFormat graphicsFormat = TextureFormatSupport.SelectFormat("Heightfield", "HeightfieldTex", GraphicsFormat.R8_UNorm, GraphicsFormat.R16_UNorm, GraphicsFormatUsage.Sample | GraphicsFormatUsage.ReadPixels | GraphicsFormatUsage.LoadStore, this);
			if (graphicsFormat != GraphicsFormat.None)
			{
				RenderTextureDescriptor renderTextureDescriptor = new RenderTextureDescriptor(mapWidth, mapDepth, graphicsFormat, 0);
				renderTextureDescriptor.enableRandomWrite = true;
				renderTextureDescriptor.useMipMap = false;
				renderTextureDescriptor.sRGB = false;
				RenderTextureDescriptor desc = renderTextureDescriptor;
				heightfieldTexture = new RenderTexture(desc)
				{
					name = "HeightfieldTex",
					filterMode = FilterMode.Point,
					wrapMode = TextureWrapMode.Clamp,
					anisoLevel = 0
				};
				heightfieldTexture.Create();
			}
			GraphicsFormat graphicsFormat2 = TextureFormatSupport.SelectFormat("Heightfield", "HeightfieldEffectsTex", GraphicsFormat.R32G32_SFloat, GraphicsFormat.R16G16_SFloat, GraphicsFormatUsage.Sample | GraphicsFormatUsage.ReadPixels | GraphicsFormatUsage.LoadStore, this);
			if (graphicsFormat2 != GraphicsFormat.None)
			{
				RenderTextureDescriptor renderTextureDescriptor = new RenderTextureDescriptor(4096, 4096, graphicsFormat2, 0);
				renderTextureDescriptor.enableRandomWrite = true;
				renderTextureDescriptor.useMipMap = false;
				renderTextureDescriptor.sRGB = false;
				RenderTextureDescriptor desc2 = renderTextureDescriptor;
				effectsTexture = new RenderTexture(desc2)
				{
					name = "HeightfieldEffectsTex",
					filterMode = FilterMode.Bilinear,
					wrapMode = TextureWrapMode.Clamp,
					anisoLevel = 0
				};
				effectsTexture.Create();
			}
			if (material != null)
			{
				materialHighQuality = new Material(material);
				materialHighQuality.EnableKeyword("HEIGHTFIELD_ROUNDED");
			}
			if ((bool)collisionComputeShader)
			{
				collisionKernel = collisionComputeShader.FindKernel("ApplyHeightfield");
				SetHeightfieldUniforms(collisionComputeShader, collisionKernel);
			}
			if ((bool)modifyComputeShader)
			{
				modifyKernel = modifyComputeShader.FindKernel("ModifyHeightfield");
				copyKernel = modifyComputeShader.FindKernel("CopyToTexture");
				copyEffectsKernel = modifyComputeShader.FindKernel("CopyEffectsToTexture");
				effectsModifyKernel = modifyComputeShader.FindKernel("ModifyEffectsTexture");
				clearEffectsKernel = modifyComputeShader.FindKernel("ClearEffectsTexture");
				uploadEffectsKernel = modifyComputeShader.FindKernel("UploadEffectsTexture");
			}
			SetGlobalHeightfieldUniforms();
			QueueUpload();
			Bounds bounds = new Bounds(Vector3.zero, new Vector3(2047f, 256f, 2047f));
			if (centerMeshLowQuality != null)
			{
				centerMeshLowQuality.bounds = bounds;
			}
			if (centerHighQualityMesh != null)
			{
				centerHighQualityMesh.bounds = bounds;
			}
			if (centerRingHighQuality != null)
			{
				centerRingHighQuality.bounds = bounds;
			}
			if (lodMesh != null)
			{
				lodMesh.bounds = bounds;
			}
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("heightfield", this, 50, SaveWorldSerialization, LoadWorldSerialization);
			}
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanWrite)
			{
				throw new ArgumentException("A writable stream is required.", "stream");
			}
			if (!box3dHeightValues.IsCreated || effectsTexture == null)
			{
				throw new InvalidOperationException("Heightfield data is not initialized.");
			}
			byte[] rawHeights = new byte[box3dHeightValues.Length];
			for (int i = 0; i < rawHeights.Length; i++)
			{
				rawHeights[i] = WorldHeightToRawHeight(box3dHeightValues[i]);
			}
			Vector2[] effects = null;
			Exception readbackError = null;
			bool complete = false;
			AsyncGPUReadback.Request(effectsTexture, 0, EffectsReadbackFormat, (AsyncGPUReadbackRequest request) =>
			{
				try
				{
					if (request.hasError)
					{
						throw new InvalidOperationException("Heightfield effects readback failed.");
					}
					NativeArray<Vector2> data = request.GetData<Vector2>();
					effects = new Vector2[data.Length];
					data.CopyTo(effects);
				}
				catch (Exception ex)
				{
					readbackError = ex;
				}
				finally
				{
					complete = true;
				}
			});
			while (!complete)
			{
				yield return null;
			}
			if (readbackError != null)
			{
				throw readbackError;
			}
			if (effects == null || effects.Length != effectsTexture.width * effectsTexture.height)
			{
				throw new InvalidDataException("Heightfield effects readback returned an unexpected size.");
			}
			List<EffectsEdit> list = new List<EffectsEdit>();
			for (int num = 0; num < effectsTexture.height; num++)
			{
				for (int num2 = 0; num2 < effectsTexture.width; num2++)
				{
					Vector2 vector = effects[num * effectsTexture.width + num2];
					if (vector.x != 0f || vector.y != 0f)
					{
						list.Add(new EffectsEdit
						{
							texX = num2,
							texZ = num,
							cullValue = vector.x,
							maskValue = vector.y
						});
					}
				}
			}
			using BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
			Tools.WriteSerializationMagic(binaryWriter, 72, 70, 68);
			binaryWriter.Write(mapWidth);
			binaryWriter.Write(mapDepth);
			binaryWriter.Write(-2048);
			binaryWriter.Write(-2048);
			binaryWriter.Write(rawHeights.Length);
			binaryWriter.Write(rawHeights);
			binaryWriter.Write(effectsTexture.width);
			binaryWriter.Write(effectsTexture.height);
			binaryWriter.Write(list.Count);
			for (int num3 = 0; num3 < list.Count; num3++)
			{
				EffectsEdit effectsEdit = list[num3];
				binaryWriter.Write(effectsEdit.texX);
				binaryWriter.Write(effectsEdit.texZ);
				binaryWriter.Write(effectsEdit.cullValue);
				binaryWriter.Write(effectsEdit.maskValue);
			}
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			if (modifyComputeShader == null || effectsTexture == null || clearEffectsKernel < 0 || uploadEffectsKernel < 0)
			{
				throw new InvalidOperationException("Heightfield effects upload is not initialized.");
			}
			HeightfieldWorldSnapshot heightfieldWorldSnapshot = ReadWorldSnapshot(stream);
			pendingHeightSets.Clear();
			pendingEffectsSets.Clear();
			for (int i = 0; i < heightfieldWorldSnapshot.heights.Length; i++)
			{
				box3dHeightValues[i] = (float)(int)heightfieldWorldSnapshot.heights[i] * 0.5f;
			}
			chunkHeightRanges.Clear();
			QueueUpload();
			modifyComputeShader.SetTexture(clearEffectsKernel, Constants.effectsModifyTexID, effectsTexture);
			modifyComputeShader.SetInt(Constants.effectsTextureWidthID, effectsTexture.width);
			modifyComputeShader.SetInt(Constants.effectsTextureDepthID, effectsTexture.height);
			modifyComputeShader.Dispatch(clearEffectsKernel, (effectsTexture.width + 7) / 8, (effectsTexture.height + 7) / 8, 1);
			if (heightfieldWorldSnapshot.effects.Length != 0)
			{
				if (effectsEditBuffer == null || effectsEditBuffer.count < heightfieldWorldSnapshot.effects.Length)
				{
					effectsEditBuffer?.Release();
					effectsEditBuffer = new ComputeBuffer(Mathf.Max(heightfieldWorldSnapshot.effects.Length, 16), 16);
				}
				effectsEditBuffer.SetData(heightfieldWorldSnapshot.effects, 0, 0, heightfieldWorldSnapshot.effects.Length);
				modifyComputeShader.SetBuffer(uploadEffectsKernel, Constants.effectsEditsID, effectsEditBuffer);
				modifyComputeShader.SetTexture(uploadEffectsKernel, Constants.effectsModifyTexID, effectsTexture);
				DispatchEffectsEdits(uploadEffectsKernel, heightfieldWorldSnapshot.effects.Length);
			}
			yield return null;
		}

		private HeightfieldWorldSnapshot ReadWorldSnapshot(Stream stream)
		{
			if (stream == null || !stream.CanRead)
			{
				throw new ArgumentException("A readable stream is required.", "stream");
			}
			using BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
			Tools.ReadSerializationMagic(binaryReader, stream, 72, 70, 68, "heightfield section");
			int num = binaryReader.ReadInt32();
			int num2 = binaryReader.ReadInt32();
			int num3 = binaryReader.ReadInt32();
			int num4 = binaryReader.ReadInt32();
			int num5 = binaryReader.ReadInt32();
			if (num != mapWidth || num2 != mapDepth || num3 != -2048 || num4 != -2048 || num5 != mapWidth * mapDepth)
			{
				throw new InvalidDataException("Heightfield dimensions or origin do not match this scene.");
			}
			byte[] array = binaryReader.ReadBytes(num5);
			if (array.Length != num5)
			{
				throw new InvalidDataException("Heightfield section ended during height data.");
			}
			int num6 = binaryReader.ReadInt32();
			int num7 = binaryReader.ReadInt32();
			int num8 = ((effectsTexture != null) ? effectsTexture.width : 4096);
			int num9 = ((effectsTexture != null) ? effectsTexture.height : 4096);
			if (num6 != num8 || num7 != num9)
			{
				throw new InvalidDataException("Heightfield effects dimensions do not match this scene.");
			}
			int num10 = binaryReader.ReadInt32();
			long num11 = (long)num6 * (long)num7;
			if (num10 < 0 || num10 > num11)
			{
				throw new InvalidDataException("Invalid heightfield effects count.");
			}
			EffectsEdit[] array2 = new EffectsEdit[num10];
			for (int i = 0; i < num10; i++)
			{
				int num12 = binaryReader.ReadInt32();
				int num13 = binaryReader.ReadInt32();
				if ((uint)num12 >= (uint)num6 || (uint)num13 >= (uint)num7)
				{
					throw new InvalidDataException("Heightfield effects coordinate is out of range.");
				}
				array2[i] = new EffectsEdit
				{
					texX = num12,
					texZ = num13,
					cullValue = binaryReader.ReadSingle(),
					maskValue = binaryReader.ReadSingle()
				};
			}
			if (stream.Position != stream.Length)
			{
				throw new InvalidDataException("Heightfield section contains trailing data.");
			}
			return new HeightfieldWorldSnapshot
			{
				heights = array,
				effectsWidth = num6,
				effectsDepth = num7,
				effects = array2
			};
		}

		public void QueueUpload()
		{
			generatedReadbackVersion++;
			uploadPending = true;
			chunkHeightRanges.Clear();
			MarkAllBox3dChunksDirty();
		}

		public void CommitGeneratedHeightfield()
		{
			if (heightfieldTexture == null || !heightfieldTexture.IsCreated() || !box3dHeightValues.IsCreated)
			{
				return;
			}
			uploadPending = false;
			pendingHeightSets.Clear();
			int requestVersion = ++generatedReadbackVersion;
			AsyncGPUReadback.Request(heightfieldTexture, 0, HeightfieldReadbackFormat, (AsyncGPUReadbackRequest request) =>
			{
				if (requestVersion == generatedReadbackVersion && !(this == null) && box3dHeightValues.IsCreated)
				{
					if (request.hasError)
					{
						Debug.LogError("Heightfield: generated heightfield readback failed", this);
					}
					else
					{
						NativeArray<byte> data = request.GetData<byte>();
						if (data.Length != box3dHeightValues.Length)
						{
							Debug.LogError("Heightfield: generated heightfield readback returned an unexpected size", this);
						}
						else
						{
							for (int i = 0; i < data.Length; i++)
							{
								box3dHeightValues[i] = (float)(int)data[i] * 0.5f;
							}
							chunkHeightRanges.Clear();
							MarkAllBox3dChunksDirty();
							OnAllTilesUploaded?.Invoke();
						}
					}
				}
			});
		}

		public bool ClearEffectsTexture()
		{
			if (effectsTexture == null || !effectsTexture.IsCreated())
			{
				return false;
			}
			if (modifyComputeShader == null || clearEffectsKernel < 0)
			{
				Debug.LogError("Heightfield: effects texture clear is not initialized", this);
				return false;
			}
			pendingEffectsSets.Clear();
			modifyComputeShader.SetTexture(clearEffectsKernel, Constants.effectsModifyTexID, effectsTexture);
			modifyComputeShader.SetInt(Constants.effectsTextureWidthID, effectsTexture.width);
			modifyComputeShader.SetInt(Constants.effectsTextureDepthID, effectsTexture.height);
			modifyComputeShader.Dispatch(clearEffectsKernel, (effectsTexture.width + 8 - 1) / 8, (effectsTexture.height + 8 - 1) / 8, 1);
			return true;
		}

		public void EnsureHeightfieldChunk(Vector2 xz)
		{
			EnsureHeightfieldChunk(xz.x, xz.y);
		}

		public void EnsureHeightfieldChunk(float worldX, float worldZ)
		{
			int worldX2 = Mathf.FloorToInt(worldX);
			int worldZ2 = Mathf.FloorToInt(worldZ);
			if (TryGetChunkCoordFromWorldCell(worldX2, worldZ2, out var chunkX, out var chunkZ))
			{
				Box3dChunk orCreateBox3dChunk = GetOrCreateBox3dChunk(chunkX, chunkZ);
				if (orCreateBox3dChunk.dirty || !orCreateBox3dChunk.body.IsValid)
				{
					RebuildBox3dChunk(orCreateBox3dChunk);
				}
			}
		}

		private bool TryGetChunkCoordFromWorldCell(int worldX, int worldZ, out int chunkX, out int chunkZ)
		{
			int num = worldX - -2048;
			int num2 = worldZ - -2048;
			if ((uint)num >= (uint)mapWidth || (uint)num2 >= (uint)mapDepth)
			{
				chunkX = -1;
				chunkZ = -1;
				return false;
			}
			chunkX = num / box3dChunkWidth;
			chunkZ = num2 / box3dChunkDepth;
			return true;
		}

		private static int GetChunkKey(int chunkX, int chunkZ, int chunkCountX)
		{
			return chunkZ * chunkCountX + chunkX;
		}

		private Box3dChunk GetOrCreateBox3dChunk(int chunkX, int chunkZ)
		{
			int chunkKey = GetChunkKey(chunkX, chunkZ, box3dChunkCountX);
			if (box3dChunks.TryGetValue(chunkKey, out var value))
			{
				return value;
			}
			value = new Box3dChunk
			{
				startX = chunkX * box3dChunkWidth,
				startZ = chunkZ * box3dChunkDepth,
				width = Mathf.Min(box3dChunkWidth + 1, mapWidth - chunkX * box3dChunkWidth),
				depth = Mathf.Min(box3dChunkDepth + 1, mapDepth - chunkZ * box3dChunkDepth),
				dirty = true
			};
			box3dChunks[chunkKey] = value;
			return value;
		}

		private void MarkAllBox3dChunksDirty()
		{
			foreach (Box3dChunk value in box3dChunks.Values)
			{
				value.dirty = true;
			}
		}

		private void MarkBox3dChunkDirtyForCell(int worldX, int worldZ)
		{
			if (TryGetChunkCoordFromWorldCell(worldX, worldZ, out var chunkX, out var chunkZ))
			{
				MarkBox3dChunkDirty(chunkX, chunkZ);
				if (chunkX > 0 && (worldX - -2048) % box3dChunkWidth == 0)
				{
					MarkBox3dChunkDirty(chunkX - 1, chunkZ);
				}
				if (chunkZ > 0 && (worldZ - -2048) % box3dChunkDepth == 0)
				{
					MarkBox3dChunkDirty(chunkX, chunkZ - 1);
				}
				if (chunkX > 0 && chunkZ > 0 && (worldX - -2048) % box3dChunkWidth == 0 && (worldZ - -2048) % box3dChunkDepth == 0)
				{
					MarkBox3dChunkDirty(chunkX - 1, chunkZ - 1);
				}
			}
		}

		private void MarkBox3dChunkDirty(int chunkX, int chunkZ)
		{
			int chunkKey = GetChunkKey(chunkX, chunkZ, box3dChunkCountX);
			if (box3dChunks.TryGetValue(chunkKey, out var value))
			{
				value.dirty = true;
			}
		}

		private unsafe void RebuildBox3dChunk(Box3dChunk chunk)
		{
			if (!base.isActiveAndEnabled || !box3dHeightValues.IsCreated)
			{
				return;
			}
			if (chunk.body.IsValid)
			{
				chunk.body.Destroy();
				chunk.body = default;
				chunk.shape = default;
			}
			if (chunk.heightField.IsCreated)
			{
				chunk.heightField.Destroy();
			}
			int num = chunk.width * chunk.depth;
			if (!chunk.heights.IsCreated || chunk.heights.Length != num)
			{
				if (chunk.heights.IsCreated)
				{
					chunk.heights.Dispose();
				}
				chunk.heights = new NativeArray<float>(num, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			}
			for (int i = 0; i < chunk.depth; i++)
			{
				int num2 = (chunk.startZ + i) * mapWidth + chunk.startX;
				int num3 = i * chunk.width;
				for (int j = 0; j < chunk.width; j++)
				{
					chunk.heights[num3 + j] = box3dHeightValues[num2 + j];
				}
			}
			float* unsafeReadOnlyPtr = (float*)chunk.heights.GetUnsafeReadOnlyPtr();
			ReadOnlySpan<float> heights = new ReadOnlySpan<float>(unsafeReadOnlyPtr, num);
			chunk.heightField = HeightField.Create(heights, chunk.width, chunk.depth, new float3(1f, 1f, 1f), 0f, 127.5f);
			Box3dWorld instance = Box3dWorld.Instance;
			BodyDef def = BodyDef.Default;
			def.Type = BodyType.Static;
			def.Position = new float3(-2048 + chunk.startX, 0f, -2048 + chunk.startZ);
			chunk.body = instance.World.CreateBody(in def);
			ShapeDef def2 = ((World.box3DManager != null) ? World.box3DManager.CreateShapeDef() : ShapeDef.Default);
			chunk.shape = chunk.body.CreateHeightFieldShape(in def2, chunk.heightField);
			chunk.dirty = false;
		}

		private void SetGlobalHeightfieldUniforms()
		{
			Shader.SetGlobalTexture(Constants.heightfieldTexID, heightfieldTexture);
			Shader.SetGlobalInteger(Constants.heightfieldMapWidthID, mapWidth);
			Shader.SetGlobalInteger(Constants.heightfieldMapDepthID, mapDepth);
			Shader.SetGlobalInteger(Constants.heightfieldMinXID, -2048);
			Shader.SetGlobalInteger(Constants.heightfieldMinZID, -2048);
			Shader.SetGlobalFloat(Constants.heightfieldMaxYID, 127.5f);
			Shader.SetGlobalTexture(Constants.heightfieldEffectsTexID, effectsTexture);
			if (material != null)
			{
				material.SetTexture(Constants.heightfieldEffectsTexID, effectsTexture);
			}
			if (materialHighQuality != null)
			{
				materialHighQuality.SetTexture(Constants.heightfieldEffectsTexID, effectsTexture);
			}
		}

		public void SetEffectsTexturePixel(int worldX, int worldZ, float cullValue, float maskValue = 0f)
		{
			int num = worldX - -2048;
			int num2 = worldZ - -2048;
			if (!(effectsTexture == null) && (uint)num < (uint)effectsTexture.width && (uint)num2 < (uint)effectsTexture.height)
			{
				pendingEffectsSets.Add((worldX, worldZ, cullValue, maskValue));
			}
		}

		public void NotifyEffectsTexturePixelChange(int2 cell)
		{
			OnEffectsTexturePixelChange?.Invoke(cell);
		}

		public void GetEffectsTexturePixel(int worldX, int worldZ, Action<bool, float, float> onComplete)
		{
			int num = worldX - -2048;
			int num2 = worldZ - -2048;
			if (onComplete == null)
			{
				return;
			}
			if (effectsTexture == null || (uint)num >= (uint)effectsTexture.width || (uint)num2 >= (uint)effectsTexture.height)
			{
				onComplete(arg1: false, 0f, 0f);
				return;
			}
			AsyncGPUReadback.Request(effectsTexture, 0, num, 1, num2, 1, 0, 1, EffectsReadbackFormat, (AsyncGPUReadbackRequest request) =>
			{
				if (request.hasError)
				{
					onComplete(arg1: false, 0f, 0f);
				}
				else
				{
					NativeArray<Vector2> data = request.GetData<Vector2>();
					if (data.Length == 0)
					{
						onComplete(arg1: false, 0f, 0f);
					}
					else
					{
						Vector2 vector = data[0];
						onComplete(arg1: true, vector.x, vector.y);
					}
				}
			});
		}

		private void DispatchEffectsEdits(int kernel, int count)
		{
			if (count > 0)
			{
				int num = Mathf.Min(65535, (count + 8 - 1) / 8);
				int num2 = num * 8;
				int threadGroupsY = (count - 1) / num2 + 1;
				modifyComputeShader.SetInt(Constants.effectsEditCountID, count);
				modifyComputeShader.SetInt(Constants.effectsDispatchWidthID, num2);
				modifyComputeShader.Dispatch(kernel, num, threadGroupsY, 1);
			}
		}

		private void SetHeightfieldUniforms(ComputeShader cs, int kernel)
		{
			cs.SetTexture(kernel, Constants.heightfieldTexID, heightfieldTexture);
			cs.SetInt(Constants.heightfieldMapWidthID, mapWidth);
			cs.SetInt(Constants.heightfieldMapDepthID, mapDepth);
			cs.SetInt(Constants.heightfieldMinXID, -2048);
			cs.SetInt(Constants.heightfieldMinZID, -2048);
			cs.SetFloat(Constants.heightfieldMaxYID, 127.5f);
		}

		public void BindToComputeShader(ComputeShader cs, int kernel)
		{
			SetHeightfieldUniforms(cs, kernel);
		}

		public byte GetRawHeight(int worldX, int worldZ)
		{
			int num = worldX - -2048;
			int num2 = worldZ - -2048;
			if ((uint)num >= (uint)mapWidth || (uint)num2 >= (uint)mapDepth)
			{
				return 0;
			}
			return WorldHeightToRawHeight(box3dHeightValues[num2 * mapWidth + num]);
		}

		public float GetWorldHeight(float worldX, float worldZ)
		{
			int num = Mathf.FloorToInt(worldX);
			int num2 = Mathf.FloorToInt(worldZ);
			float num3 = worldX - (float)num;
			float num4 = worldZ - (float)num2;
			int num5 = num - -2048;
			int num6 = num2 - -2048;
			float num9;
			float num10;
			float num11;
			float num12;
			if ((uint)num5 < (uint)(mapWidth - 1) && (uint)num6 < (uint)(mapDepth - 1))
			{
				int num7 = num6 * mapWidth + num5;
				int num8 = num7 + mapWidth;
				num9 = box3dHeightValues[num7];
				num10 = box3dHeightValues[num7 + 1];
				num11 = box3dHeightValues[num8];
				num12 = box3dHeightValues[num8 + 1];
			}
			else
			{
				num9 = GetScaledHeight(num, num2);
				num10 = GetScaledHeight(num + 1, num2);
				num12 = GetScaledHeight(num + 1, num2 + 1);
				num11 = GetScaledHeight(num, num2 + 1);
			}
			if (num3 >= num4)
			{
				return num9 + (num10 - num9) * num3 + (num12 - num10) * num4;
			}
			return num9 + (num12 - num11) * num3 + (num11 - num9) * num4;
		}

		public float GetWorldHeightAtQuadCenter(int worldX, int worldZ)
		{
			return GetWorldHeight((float)worldX + 0.5f, (float)worldZ + 0.5f);
		}

		public void GetCellHeights(int worldX, int worldZ, out float minCornerHeight, out float centerHeight)
		{
			float num = (float)(int)GetRawHeight(worldX, worldZ) * 0.5f;
			float b = (float)(int)GetRawHeight(worldX + 1, worldZ) * 0.5f;
			float num2 = (float)(int)GetRawHeight(worldX + 1, worldZ + 1) * 0.5f;
			float b2 = (float)(int)GetRawHeight(worldX, worldZ + 1) * 0.5f;
			minCornerHeight = Mathf.Min(Mathf.Min(num, b), Mathf.Min(num2, b2));
			centerHeight = (num + num2) * 0.5f;
		}

		public void GetCellCornerHeights(int worldX, int worldZ, out float hA, out float hB, out float hC, out float hD)
		{
			hA = (float)(int)GetRawHeight(worldX, worldZ) * 0.5f;
			hB = (float)(int)GetRawHeight(worldX + 1, worldZ) * 0.5f;
			hC = (float)(int)GetRawHeight(worldX + 1, worldZ + 1) * 0.5f;
			hD = (float)(int)GetRawHeight(worldX, worldZ + 1) * 0.5f;
		}

		public float GetScaledHeight(int worldX, int worldZ)
		{
			int num = worldX - -2048;
			int num2 = worldZ - -2048;
			if ((uint)num >= (uint)mapWidth || (uint)num2 >= (uint)mapDepth)
			{
				return 0f;
			}
			return box3dHeightValues[num2 * mapWidth + num];
		}

		public bool IsAboveSurface(Bounds localBounds, Matrix4x4 matrix, float leeway = 0.25f)
		{
			Vector3 min = localBounds.min;
			Vector3 max = localBounds.max;
			int num = Mathf.RoundToInt(min.x);
			int num2 = Mathf.RoundToInt(max.x);
			int num3 = Mathf.RoundToInt(min.z);
			int num4 = Mathf.RoundToInt(max.z);
			max.y += 0.01f;
			int num5 = 0;
			int num6 = 0;
			for (int i = num; i < num2; i++)
			{
				for (int j = num3; j < num4; j++)
				{
					num5++;
					int num7 = 0;
					Vector3 vector = matrix.MultiplyPoint3x4(new Vector3(i, max.y, j));
					float worldHeight = GetWorldHeight(vector.x, vector.z);
					if (vector.y < worldHeight - leeway)
					{
						return false;
					}
					if (vector.y < worldHeight)
					{
						num7++;
					}
					Vector3 vector2 = matrix.MultiplyPoint3x4(new Vector3(i + 1, max.y, j));
					float worldHeight2 = GetWorldHeight(vector2.x, vector2.z);
					if (vector2.y < worldHeight2 - leeway)
					{
						return false;
					}
					if (vector2.y < worldHeight2)
					{
						num7++;
					}
					Vector3 vector3 = matrix.MultiplyPoint3x4(new Vector3(i + 1, max.y, j + 1));
					float worldHeight3 = GetWorldHeight(vector3.x, vector3.z);
					if (vector3.y < worldHeight3 - leeway)
					{
						return false;
					}
					if (vector3.y < worldHeight3)
					{
						num7++;
					}
					Vector3 vector4 = matrix.MultiplyPoint3x4(new Vector3(i, max.y, j + 1));
					float worldHeight4 = GetWorldHeight(vector4.x, vector4.z);
					if (vector4.y < worldHeight4 - leeway)
					{
						return false;
					}
					if (vector4.y < worldHeight4)
					{
						num7++;
					}
					if (num7 >= 2)
					{
						num6++;
					}
				}
			}
			if (num5 > 0 && (float)num6 / (float)num5 > 0.25f)
			{
				return false;
			}
			return true;
		}

		public HeightfieldJobData CreateJobData()
		{
			return new HeightfieldJobData
			{
				heights = box3dHeightValues,
				mapWidth = mapWidth,
				mapDepth = mapDepth,
				heightScale = 0.5f
			};
		}

		public bool IsChunkUnderground(int chunkCeilingY, int chunkMinX, int chunkMinZ, int chunkMaxX, int chunkMaxZ)
		{
			return (float)chunkCeilingY < GetChunkHeightRange(chunkMinX, chunkMinZ, chunkMaxX, chunkMaxZ).minHeight;
		}

		public ChunkHeightRange GetChunkHeightRange(int minX, int minZ, int maxX, int maxZ)
		{
			uint key = Cell.Pack(new Vector3Int(minX, 0, minZ));
			if (chunkHeightRanges.TryGetValue(key, out var value))
			{
				return value;
			}
			float num = float.MaxValue;
			float num2 = 0f;
			for (int i = minX; i <= maxX; i++)
			{
				for (int j = minZ; j <= maxZ; j++)
				{
					float num3 = (float)(int)GetRawHeight(i, j) * 0.5f;
					if (num3 < num)
					{
						num = num3;
					}
					if (num3 > num2)
					{
						num2 = num3;
					}
				}
			}
			if (num == float.MaxValue)
			{
				num = 0f;
			}
			ChunkHeightRange chunkHeightRange = new ChunkHeightRange
			{
				minHeight = num,
				maxHeight = num2
			};
			chunkHeightRanges[key] = chunkHeightRange;
			return chunkHeightRange;
		}

		public void CopyHeightTexture(Texture2D texture)
		{
			if (texture.width != mapWidth || texture.height != mapDepth)
			{
				Debug.LogError($"Heightfield: texture size ({texture.width}x{texture.height}) must match map size ({mapWidth}x{mapDepth})");
				return;
			}
			Color32[] pixels = texture.GetPixels32();
			for (int i = 0; i < mapDepth; i++)
			{
				for (int j = 0; j < mapWidth; j++)
				{
					box3dHeightValues[i * mapWidth + j] = (float)(int)pixels[i * mapWidth + j].r * 0.5f;
				}
			}
			QueueUpload();
		}

		public void CopyEffectsTexture(Texture2D texture)
		{
			if (texture == null)
			{
				Debug.LogError("Heightfield: effects source texture is null");
			}
			else if (effectsTexture == null || texture.width != effectsTexture.width || texture.height != effectsTexture.height)
			{
				Debug.LogError($"Heightfield: effects texture size ({texture.width}x{texture.height}) must match effects map size ({effectsTexture?.width}x{effectsTexture?.height})");
			}
			else if (modifyComputeShader == null || copyEffectsKernel < 0)
			{
				Debug.LogError("Heightfield: effects texture upload is not initialized");
			}
			else
			{
				modifyComputeShader.SetTexture(copyEffectsKernel, Constants.effectsCopySourceID, texture);
				modifyComputeShader.SetTexture(copyEffectsKernel, Constants.effectsModifyTexID, effectsTexture);
				modifyComputeShader.SetInt(Constants.copyEffectsWidthID, effectsTexture.width);
				modifyComputeShader.SetInt(Constants.copyEffectsDepthID, effectsTexture.height);
				modifyComputeShader.Dispatch(copyEffectsKernel, (effectsTexture.width + 7) / 8, (effectsTexture.height + 7) / 8, 1);
			}
		}

		public unsafe void UploadAllTiles()
		{
			byte* unsafePtr = (byte*)flatStaging.GetUnsafePtr();
			for (int i = 0; i < box3dHeightValues.Length; i++)
			{
				unsafePtr[i] = WorldHeightToRawHeight(box3dHeightValues[i]);
			}
			if (modifyComputeShader == null)
			{
				Debug.LogError("Heightfield: modifyComputeShader not assigned");
				return;
			}
			copyBuffer.SetData(flatStaging);
			modifyComputeShader.SetBuffer(copyKernel, Constants.copySourceDataID, copyBuffer);
			modifyComputeShader.SetTexture(copyKernel, Constants.heightfieldModifyTexID, heightfieldTexture);
			modifyComputeShader.SetInt(Constants.copyMapWidthID, mapWidth);
			modifyComputeShader.SetInt(Constants.copyMapDepthID, mapDepth);
			modifyComputeShader.Dispatch(copyKernel, (mapWidth + 7) / 8, (mapDepth + 7) / 8, 1);
			OnAllTilesUploaded?.Invoke();
		}

		public void SetRawHeight(int worldX, int worldZ, byte height)
		{
			pendingHeightSets.Add((worldX, worldZ, height));
		}

		private void Update()
		{
			if (pendingEffectsSets.Count > 0 && modifyComputeShader != null)
			{
				int count = pendingEffectsSets.Count;
				if (effectsEditBuffer == null || effectsEditBuffer.count < count)
				{
					effectsEditBuffer?.Release();
					effectsEditBuffer = new ComputeBuffer(Mathf.Max(count, 16), 16);
				}
				if (effectsEditArray.Length < count)
				{
					effectsEditArray = new EffectsEdit[count * 2];
				}
				for (int i = 0; i < count; i++)
				{
					var (num, num2, cullValue, maskValue) = pendingEffectsSets[i];
					effectsEditArray[i] = new EffectsEdit
					{
						texX = num - -2048,
						texZ = num2 - -2048,
						cullValue = cullValue,
						maskValue = maskValue
					};
				}
				effectsEditBuffer.SetData(effectsEditArray, 0, 0, count);
				modifyComputeShader.SetBuffer(effectsModifyKernel, Constants.effectsEditsID, effectsEditBuffer);
				modifyComputeShader.SetTexture(effectsModifyKernel, Constants.effectsModifyTexID, effectsTexture);
				DispatchEffectsEdits(effectsModifyKernel, count);
				for (int j = 0; j < count; j++)
				{
					var (x, y, _, _) = pendingEffectsSets[j];
					OnEffectsTexturePixelChange?.Invoke(new int2(x, y));
				}
				pendingEffectsSets.Clear();
			}
			if (pendingHeightSets.Count > 0)
			{
				foreach (var pendingHeightSet in pendingHeightSets)
				{
					int item = pendingHeightSet.worldX;
					int item2 = pendingHeightSet.worldZ;
					byte item3 = pendingHeightSet.height;
					int num3 = item - -2048;
					int num4 = item2 - -2048;
					if ((uint)num3 < (uint)mapWidth && (uint)num4 < (uint)mapDepth)
					{
						box3dHeightValues[num4 * mapWidth + num3] = (float)(int)item3 * 0.5f;
					}
				}
				chunkHeightRanges.Clear();
				for (int k = 0; k < pendingHeightSets.Count; k++)
				{
					var (worldX, worldZ, _) = pendingHeightSets[k];
					MarkBox3dChunkDirtyForCell(worldX, worldZ);
				}
				if (!uploadPending && modifyComputeShader != null)
				{
					int count2 = pendingHeightSets.Count;
					if (editBuffer == null || editBuffer.count < count2)
					{
						editBuffer?.Release();
						editBuffer = new ComputeBuffer(Mathf.Max(count2, 16), 12);
					}
					if (editArray.Length < count2)
					{
						editArray = new HeightEdit[count2 * 2];
					}
					for (int l = 0; l < count2; l++)
					{
						var (num5, num6, b) = pendingHeightSets[l];
						editArray[l] = new HeightEdit
						{
							texX = num5 - -2048,
							texZ = num6 - -2048,
							height = (float)(int)b / 255f
						};
					}
					editBuffer.SetData(editArray, 0, 0, count2);
					modifyComputeShader.SetBuffer(modifyKernel, Constants.editsID, editBuffer);
					modifyComputeShader.SetTexture(modifyKernel, Constants.heightfieldModifyTexID, heightfieldTexture);
					modifyComputeShader.SetInt(Constants.editCountID, count2);
					modifyComputeShader.Dispatch(modifyKernel, (count2 + 63) / 64, 1, 1);
				}
				else if (!uploadPending)
				{
					uploadPending = true;
				}
				for (int m = 0; m < pendingHeightSets.Count; m++)
				{
					var (x2, y2, arg) = pendingHeightSets[m];
					OnHeightfieldPointModified?.Invoke(new int2(x2, y2), arg);
				}
				pendingHeightSets.Clear();
			}
			if (uploadPending)
			{
				uploadPending = false;
				UploadAllTiles();
				SetGlobalHeightfieldUniforms();
			}
		}

		private void LateUpdate()
		{
			if (centerMeshLowQuality == null || material == null)
			{
				return;
			}
			Camera main = Camera.main;
			if (main == null)
			{
				return;
			}
			Vector3 position = main.transform.position;
			Matrix4x4 matrix = Matrix4x4.TRS(new Vector3(Mathf.Round(position.x), 0f, Mathf.Round(position.z)), Quaternion.identity, Vector3.one);
			if (useHighQualityMeshes && centerHighQualityMesh != null && materialHighQuality != null)
			{
				Graphics.DrawMesh(centerHighQualityMesh, matrix, materialHighQuality, 0, null, 0, null, ShadowCastingMode.On, receiveShadows: true);
				if (centerRingHighQuality != null)
				{
					Graphics.DrawMesh(centerRingHighQuality, matrix, material, 0, null, 0, null, ShadowCastingMode.On, receiveShadows: true);
				}
			}
			else if (centerMeshLowQuality != null)
			{
				Graphics.DrawMesh(centerMeshLowQuality, matrix, material, 0, null, 0, null, ShadowCastingMode.On, receiveShadows: true);
			}
			if (lodMesh != null)
			{
				for (int i = 0; i < lodCount; i++)
				{
					float num = 1 << i;
					float num2 = num * 2f;
					Matrix4x4 matrix2 = Matrix4x4.TRS(new Vector3(Mathf.Round(position.x / num2) * num2, 0f, Mathf.Round(position.z / num2) * num2), Quaternion.identity, new Vector3(num, num, num));
					Graphics.DrawMesh(lodMesh, matrix2, material, 0, null, 0, null, ShadowCastingMode.On, receiveShadows: true);
				}
			}
		}

		public void ApplyBlockCollisions(ComputeBuffer instanceMatrices, ComputeBuffer instanceVelocities, ComputeBuffer lastTimeOnGround, int instanceCount, float collisionMargin)
		{
			if (!(collisionComputeShader == null) && instanceCount != 0 && base.isActiveAndEnabled)
			{
				collisionComputeShader.SetInt(Constants.instanceCountID, instanceCount);
				collisionComputeShader.SetFloat(Constants.collisionMarginID, collisionMargin);
				collisionComputeShader.SetFloat(Constants.currentTimeID, Time.time);
				collisionComputeShader.SetFloat(Constants.maxAirNavTimeID, GAT.maxAirNavTime);
				collisionComputeShader.SetBuffer(collisionKernel, Constants.gatInstanceMatricesID, instanceMatrices);
				collisionComputeShader.SetBuffer(collisionKernel, Constants.gatInstanceVelocitiesID, instanceVelocities);
				collisionComputeShader.SetBuffer(collisionKernel, Constants.gatLastTimeOnGroundID, lastTimeOnGround);
				int threadGroupsX = (instanceCount + 255) / 256;
				collisionComputeShader.Dispatch(collisionKernel, threadGroupsX, 1, 1);
			}
		}

		private void OnDestroy()
		{
			generatedReadbackVersion++;
			foreach (Box3dChunk value in box3dChunks.Values)
			{
				if (value.body.IsValid)
				{
					value.body.Destroy();
					value.body = default;
					value.shape = default;
				}
				if (value.heightField.IsCreated)
				{
					value.heightField.Destroy();
				}
				if (value.heights.IsCreated)
				{
					value.heights.Dispose();
				}
			}
			box3dChunks.Clear();
			if (heightfieldTexture != null)
			{
				heightfieldTexture.Release();
				UnityEngine.Object.Destroy(heightfieldTexture);
			}
			if (effectsTexture != null)
			{
				effectsTexture.Release();
				UnityEngine.Object.Destroy(effectsTexture);
			}
			editBuffer?.Release();
			editBuffer = null;
			effectsEditBuffer?.Release();
			effectsEditBuffer = null;
			copyBuffer?.Release();
			copyBuffer = null;
			if (box3dHeightValues.IsCreated)
			{
				box3dHeightValues.Dispose();
			}
			if (flatStaging.IsCreated)
			{
				flatStaging.Dispose();
			}
			if (materialHighQuality != null)
			{
				UnityEngine.Object.Destroy(materialHighQuality);
			}
		}

		public bool RaycastRay(Vector3 origin, Vector3 dir, float maxDistance, out float tHit, out Vector3 normal)
		{
			tHit = 0f;
			normal = Vector3.up;
			int num = Mathf.FloorToInt(origin.x);
			int num2 = Mathf.FloorToInt(origin.z);
			int num3 = ((dir.x > 0f) ? 1 : ((dir.x < 0f) ? (-1) : 0));
			int num4 = ((dir.z > 0f) ? 1 : ((dir.z < 0f) ? (-1) : 0));
			if (num3 == 0 && num4 == 0)
			{
				if (Mathf.Abs(dir.y) < 1E-06f)
				{
					return false;
				}
				float num5 = (GetWorldHeight(origin.x, origin.z) - origin.y) / dir.y;
				if (num5 < 0f || num5 > maxDistance)
				{
					return false;
				}
				tHit = num5;
				normal = ComputeCellNormal(origin.x, origin.z);
				return true;
			}
			float num6 = ((num3 != 0) ? (1f / Mathf.Abs(dir.x)) : float.PositiveInfinity);
			float num7 = ((num4 != 0) ? (1f / Mathf.Abs(dir.z)) : float.PositiveInfinity);
			float num8 = ((num3 > 0) ? (((float)(num + 1) - origin.x) / dir.x) : ((num3 < 0) ? (((float)num - origin.x) / dir.x) : float.PositiveInfinity));
			float num9 = ((num4 > 0) ? (((float)(num2 + 1) - origin.z) / dir.z) : ((num4 < 0) ? (((float)num2 - origin.z) / dir.z) : float.PositiveInfinity));
			float num10 = 0f;
			int num11 = int.MinValue;
			int num12 = int.MinValue;
			float num13 = 0f;
			float num14 = 0f;
			int num15 = Mathf.CeilToInt(maxDistance * 2f) + 16;
			for (int i = 0; i < num15; i++)
			{
				if (num10 > maxDistance)
				{
					return false;
				}
				if (num < -2048 || num > 2047 || num2 < -2048 || num2 > 2047)
				{
					return false;
				}
				int num16 = ((num >= 0) ? (num / 8) : (-((-num - 1) / 8) - 1));
				int num17 = ((num2 >= 0) ? (num2 / 8) : (-((-num2 - 1) / 8) - 1));
				if (num16 != num11 || num17 != num12)
				{
					num11 = num16;
					num12 = num17;
					int num18 = num16 * 8;
					int num19 = num17 * 8;
					int maxX = num18 + 8 - 1;
					int maxZ = num19 + 8 - 1;
					num14 = GetChunkHeightRange(num18, num19, maxX, maxZ).maxHeight;
					float a = ((num3 > 0) ? (((float)(num18 + 8) - origin.x) / dir.x) : ((num3 < 0) ? (((float)num18 - origin.x) / dir.x) : float.PositiveInfinity));
					float b = ((num4 > 0) ? (((float)(num19 + 8) - origin.z) / dir.z) : ((num4 < 0) ? (((float)num19 - origin.z) / dir.z) : float.PositiveInfinity));
					num13 = Mathf.Min(a, b);
					float num20 = Mathf.Min(num13, maxDistance);
					float a2 = origin.y + dir.y * num10;
					float b2 = origin.y + dir.y * num20;
					if (Mathf.Min(a2, b2) > num14 + 1E-05f)
					{
						float num21 = num13 + 1E-05f;
						if (num21 >= maxDistance)
						{
							return false;
						}
						Vector3 vector = origin + dir * num21;
						num = Mathf.FloorToInt(vector.x);
						num2 = Mathf.FloorToInt(vector.z);
						num8 = ((num3 > 0) ? (((float)(num + 1) - origin.x) / dir.x) : ((num3 < 0) ? (((float)num - origin.x) / dir.x) : float.PositiveInfinity));
						num9 = ((num4 > 0) ? (((float)(num2 + 1) - origin.z) / dir.z) : ((num4 < 0) ? (((float)num2 - origin.z) / dir.z) : float.PositiveInfinity));
						num10 = num21;
						continue;
					}
				}
				float num22 = Mathf.Min(Mathf.Min(num8, num9), maxDistance);
				GetCellCornerHeights(num, num2, out var hA, out var hB, out var hC, out var hD);
				float num23 = Mathf.Max(Mathf.Max(hA, hB), Mathf.Max(hC, hD));
				float num24 = Mathf.Min(Mathf.Min(hA, hB), Mathf.Min(hC, hD));
				float a3 = origin.y + dir.y * num10;
				float b3 = origin.y + dir.y * num22;
				float num25 = Mathf.Min(a3, b3);
				float num26 = Mathf.Max(a3, b3);
				if (num25 <= num23 + 1E-05f && num26 >= num24 - 1E-05f)
				{
					Vector3 vector2 = new Vector3(num, hA, num2);
					Vector3 vector3 = new Vector3(num + 1, hB, num2);
					Vector3 vector4 = new Vector3(num + 1, hC, num2 + 1);
					Vector3 vector5 = new Vector3(num, hD, num2 + 1);
					float num27 = float.MaxValue;
					Vector3 vector6 = Vector3.up;
					bool flag = false;
					if (RayTriangle(origin, dir, vector2, vector3, vector4, out var t) && t >= num10 - 1E-05f && t <= num22 + 1E-05f && t < num27)
					{
						num27 = t;
						vector6 = Vector3.Cross(vector3 - vector2, vector4 - vector2).normalized;
						flag = true;
					}
					if (RayTriangle(origin, dir, vector2, vector4, vector5, out var t2) && t2 >= num10 - 1E-05f && t2 <= num22 + 1E-05f && t2 < num27)
					{
						num27 = t2;
						vector6 = Vector3.Cross(vector4 - vector2, vector5 - vector2).normalized;
						flag = true;
					}
					if (flag)
					{
						tHit = Mathf.Max(0f, num27);
						normal = ((vector6.y < 0f) ? (-vector6) : vector6);
						return true;
					}
				}
				if (num8 < num9)
				{
					num += num3;
					num10 = num8;
					num8 += num6;
				}
				else
				{
					num2 += num4;
					num10 = num9;
					num9 += num7;
				}
			}
			return false;
		}

		public Vector3 ComputeCellNormal(float worldX, float worldZ)
		{
			int num = Mathf.FloorToInt(worldX);
			int num2 = Mathf.FloorToInt(worldZ);
			float num3 = worldX - (float)num;
			float num4 = worldZ - (float)num2;
			GetCellCornerHeights(num, num2, out var hA, out var hB, out var hC, out var hD);
			Vector3 vector = new Vector3(num, hA, num2);
			Vector3 vector2 = new Vector3(num + 1, hB, num2);
			Vector3 vector3 = new Vector3(num + 1, hC, num2 + 1);
			Vector3 vector4 = new Vector3(num, hD, num2 + 1);
			Vector3 vector5 = ((num3 >= num4) ? Vector3.Cross(vector2 - vector, vector3 - vector) : Vector3.Cross(vector3 - vector, vector4 - vector));
			vector5.Normalize();
			if (!(vector5.y < 0f))
			{
				return vector5;
			}
			return -vector5;
		}

		public static bool RayTriangle(Vector3 origin, Vector3 dir, Vector3 v0, Vector3 v1, Vector3 v2, out float t)
		{
			t = 0f;
			Vector3 vector = v1 - v0;
			Vector3 vector2 = v2 - v0;
			Vector3 rhs = Vector3.Cross(dir, vector2);
			float num = Vector3.Dot(vector, rhs);
			if (num > -1E-07f && num < 1E-07f)
			{
				return false;
			}
			float num2 = 1f / num;
			Vector3 lhs = origin - v0;
			float num3 = Vector3.Dot(lhs, rhs) * num2;
			if (num3 < 0f || num3 > 1f)
			{
				return false;
			}
			Vector3 rhs2 = Vector3.Cross(lhs, vector);
			float num4 = Vector3.Dot(dir, rhs2) * num2;
			if (num4 < 0f || num3 + num4 > 1f)
			{
				return false;
			}
			float num5 = Vector3.Dot(vector2, rhs2) * num2;
			if (num5 < 0f)
			{
				return false;
			}
			t = num5;
			return true;
		}
	}
}
