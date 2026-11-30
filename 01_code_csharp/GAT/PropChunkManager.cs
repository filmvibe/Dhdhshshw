using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace GAT
{
	public class PropChunkManager : MonoBehaviour, IWorldSerializationParticipant
	{
		private struct PropRenderLodConfig
		{
			public Vector4 distanceOcclusion;

			public Vector4 offsetValid;
		}

		private struct PropRenderInstance
		{
			public uint packedPosition;

			public uint packedAxis;
		}

		private struct PropDrawArgs
		{
			public uint indexCountPerInstance;

			public uint instanceCount;

			public uint startIndex;

			public uint baseVertexIndex;

			public uint startInstance;
		}

		private struct PendingPropEdit
		{
			public uint packedCell;

			public uint packedLane;
		}

		private struct PropPixelEdit
		{
			public uint ledgerPixelX;

			public uint ledgerPixelZ;

			public uint ledgerLaneMask;

			public uint lane0;

			public uint lane1;

			public uint lane2;

			public uint lane3;
		}

		private struct PropTypeConfig
		{
			public Vector4 randomnessCollision;

			public Vector4 shape;
		}

		public struct PropCollisionInstance
		{
			public Vector3 rootPos;

			public int worldX;

			public int worldZ;

			public int typeIndex;

			public float baseY;

			public float collisionRadius;

			public float collisionHeight;

			public EnvironmentMesh prop;
		}

		private sealed class RenderTypeState
		{
			public EnvironmentMesh prop;

			public Material[] materials;

			public int[] forwardPasses;

			public int[] shadowPasses;

			public MaterialPropertyBlock[] forwardProperties;

			public MaterialPropertyBlock[] shadowProperties;
		}

		private sealed class RetiredRenderBuffers
		{
			public ComputeBuffer[] outputPair = new ComputeBuffer[2];

			public ComputeBuffer[] argsPair = new ComputeBuffer[2];

			public ComputeBuffer[] rangesPair = new ComputeBuffer[2];

			public ComputeBuffer[] cursorsPair = new ComputeBuffer[2];

			public ComputeBuffer[] shadowOutputPair = new ComputeBuffer[2];

			public ComputeBuffer[] shadowArgsPair = new ComputeBuffer[2];

			public ComputeBuffer[] shadowRangesPair = new ComputeBuffer[2];

			public ComputeBuffer[] shadowCursorsPair = new ComputeBuffer[2];

			public GraphicsFence[] outputFences = new GraphicsFence[2];

			public bool[] outputFenceValid = new bool[2];

			public ComputeBuffer lodConfigs;
		}

		private const int MapThreads = 8;

		private const int EditThreads = 64;

		private const int MaxWindowSideCells = 1024;

		private const int MaxPropLodCount = 2;

		private const int MaxPropTypes = 63;

		private const int MaxCollisionTypes = 4;

		private const int WorldSideCells = 4096;

		private const int LedgerSidePixels = 2048;

		private const int LedgerPixelCount = 4194304;

		private const int LedgerByteCount = 16777216;

		[SerializeField]
		private List<EnvironmentMesh> propMeshes = new List<EnvironmentMesh>();

		[SerializeField]
		private CameraChunkChangeListener cameraChunkListener;

		[SerializeField]
		private ComputeShader mapComputeShader;

		[SerializeField]
		private ComputeShader collisionComputeShader;

		[SerializeField]
		private ComputeShader renderComputeShader;

		[SerializeField]
		private Transform mainLight;

		[SerializeField]
		[Min(0f)]
		private float maxShadowCasterDistance = 200f;

		[SerializeField]
		[Min(0f)]
		private float shadowOBBDilate = 10f;

		[SerializeField]
		[Min(0f)]
		private float frustumHeightOffset = 10f;

		private float viewDistanceMultiplier = 1f;

		[SerializeField]
		private PropCollisionDefinition[] collisionDefinitions = new PropCollisionDefinition[4]
		{
			new PropCollisionDefinition
			{
				radius = 0f,
				height = 0f,
				baseOffset = 0f
			},
			new PropCollisionDefinition
			{
				radius = 0.3f,
				height = 2f,
				baseOffset = 0f
			},
			new PropCollisionDefinition
			{
				radius = 0.2f,
				height = 8f,
				baseOffset = 0f
			},
			new PropCollisionDefinition
			{
				radius = 0.5f,
				height = 12f,
				baseOffset = 0f
			}
		};

		private readonly List<PendingPropEdit> pendingEdits = new List<PendingPropEdit>();

		private readonly Dictionary<ulong, int> pixelEditIndices = new Dictionary<ulong, int>();

		private readonly List<PropPixelEdit> pixelEdits = new List<PropPixelEdit>();

		private RenderTexture propLedger;

		private RTHandle propLedgerHandle;

		private RTHandle heightfieldTextureHandle;

		private ComputeBuffer propEditsBuffer;

		private ComputeBuffer propTypeCountsBuffer;

		private ComputeBuffer ledgerSerializationBuffer;

		private ComputeBuffer propTypeConfigBuffer;

		private readonly List<RenderTypeState> renderStates = new List<RenderTypeState>();

		private int windowSideCells;

		private int windowOriginX;

		private int windowOriginZ;

		private Vector2Int committedCameraChunk;

		private bool windowReady;

		private bool loggedInvalidWindow;

		private bool loggedInvalidMapResources;

		private bool ledgerReady;

		private uint[] pendingLedgerData;

		private int clearLedgerKernel = -1;

		private int applyPropEditsKernel = -1;

		private int clearPropTypeCountsKernel = -1;

		private int countPropRegionKernel = -1;

		private int readPropCellsKernel = -1;

		private int copyLedgerToBufferKernel = -1;

		private int copyBufferToLedgerKernel = -1;

		private int applyPropCollisionsKernel = -1;

		private int applyBerserkPropCollisionsKernel = -1;

		private int buildRenderRangesKernel = -1;

		private int writeRenderKernel = -1;

		private int writeShadowKernel = -1;

		private int buildDrawArgsKernel = -1;

		private static readonly PropCollisionInstance[] EmptyPropCollisionInstances = Array.Empty<PropCollisionInstance>();

		private readonly ComputeBufferPool propTypeConfigPool = ComputeBufferPool.GetShared(Marshal.SizeOf<PropTypeConfig>(), ComputeBufferType.Default);

		private readonly ComputeBufferPool propRenderLodConfigPool = ComputeBufferPool.GetShared(Marshal.SizeOf<PropRenderLodConfig>(), ComputeBufferType.Default);

		private readonly ComputeBufferPool propUIntPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Default);

		private readonly ComputeBufferPool propPixelEditPool = ComputeBufferPool.GetShared(Marshal.SizeOf<PropPixelEdit>(), ComputeBufferType.Default);

		private readonly ComputeBufferPool propRenderInstancePool = ComputeBufferPool.GetShared(Marshal.SizeOf<PropRenderInstance>(), ComputeBufferType.Default);

		private readonly ComputeBufferPool propDrawArgsPool = ComputeBufferPool.GetShared(Marshal.SizeOf<PropDrawArgs>(), ComputeBufferType.DrawIndirect);

		private readonly ComputeBufferPool propRenderRangePool = ComputeBufferPool.GetShared(8, ComputeBufferType.Default);

		private readonly PropTypeConfig[] propTypeConfigValues = new PropTypeConfig[64];

		private PropRenderLodConfig[] propRenderLodConfigValues = Array.Empty<PropRenderLodConfig>();

		private PropDrawArgs[] propDrawArgsTemplates = Array.Empty<PropDrawArgs>();

		private bool propTypeConfigDirty = true;

		private bool propRenderLodConfigDirty = true;

		private bool propDrawArgsDirty = true;

		private ComputeBuffer propRenderLodConfigBuffer;

		private readonly ComputeBuffer[] propRenderOutputPair = new ComputeBuffer[2];

		private readonly ComputeBuffer[] propDrawArgsPair = new ComputeBuffer[2];

		private readonly ComputeBuffer[] propRenderRangesPair = new ComputeBuffer[2];

		private readonly ComputeBuffer[] propRenderCursorsPair = new ComputeBuffer[2];

		private readonly ComputeBuffer[] propShadowOutputPair = new ComputeBuffer[2];

		private readonly ComputeBuffer[] propShadowArgsPair = new ComputeBuffer[2];

		private readonly ComputeBuffer[] propShadowRangesPair = new ComputeBuffer[2];

		private readonly ComputeBuffer[] propShadowCursorsPair = new ComputeBuffer[2];

		private int propRenderCapacity;

		private int propRenderStableOutputIndex;

		private int propShadowStableOutputIndex;

		private int propRenderMaxLodCount;

		private int propRenderRangeCount;

		private int propRenderEpoch;

		private readonly List<RetiredRenderBuffers> retiredRenderBuffers = new List<RetiredRenderBuffers>();

		private readonly GraphicsFence[] propRenderOutputFences = new GraphicsFence[2];

		private readonly bool[] propRenderOutputFenceValid = new bool[2];

		private readonly Vector3[] renderNearFrustumCorners = new Vector3[4];

		private readonly Vector3[] renderFarFrustumCorners = new Vector3[4];

		private const string WorldSerializationSectionId = "props";

		private static readonly Bounds PropShadowBounds = new Bounds(Vector3.zero, Vector3.one * 10000f);

		public IReadOnlyList<EnvironmentMesh> PropMeshes => propMeshes;

		public RTHandle PropLedgerRenderHandle => propLedgerHandle;

		public RTHandle HeightfieldRenderHandle
		{
			get
			{
				RenderTexture renderTexture = ((World.heightfield != null) ? World.heightfield.HeightfieldTexture : null);
				if (heightfieldTextureHandle != null && heightfieldTextureHandle.rt != renderTexture)
				{
					heightfieldTextureHandle.Release();
					heightfieldTextureHandle = null;
				}
				if (renderTexture != null && heightfieldTextureHandle == null)
				{
					heightfieldTextureHandle = RTHandles.Alloc(renderTexture);
				}
				return heightfieldTextureHandle;
			}
		}

		public int WindowSideCells => windowSideCells;

		public Vector2Int WindowOrigin => new Vector2Int(windowOriginX, windowOriginZ);

		public void SetViewDistanceMultiplier(float multiplier)
		{
			float b = Mathf.Max(0f, multiplier);
			if (!Mathf.Approximately(viewDistanceMultiplier, b))
			{
				viewDistanceMultiplier = b;
				propRenderLodConfigDirty = true;
			}
		}

		private void OnValidate()
		{
			propTypeConfigDirty = true;
			propRenderLodConfigDirty = true;
			propDrawArgsDirty = true;
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("props", this, 75, SaveWorldSerialization, LoadWorldSerialization);
			}
		}

		public bool LoadProceduralMap(RenderTexture source)
		{
			if (source == null || !source.IsCreated())
			{
				Debug.LogError("[PropChunkManager] Cannot load a missing or uncreated procedural map.", this);
				return false;
			}
			if (source.width != 2048 || source.height != 2048 || source.graphicsFormat != GraphicsFormat.R8G8B8A8_UNorm)
			{
				Debug.LogError($"[PropChunkManager] Procedural map must be {2048}x{2048} " + $"with {GraphicsFormat.R8G8B8A8_UNorm}; received {source.width}x{source.height} " + $"with {source.graphicsFormat}.", this);
				return false;
			}
			if (!EnsurePropLedger())
			{
				return false;
			}
			try
			{
				Graphics.CopyTexture(source, 0, 0, propLedger, 0, 0);
			}
			catch (Exception ex)
			{
				Debug.LogError("[PropChunkManager] Could not copy the procedural map into the prop ledger: " + ex.Message, this);
				return false;
			}
			pendingEdits.Clear();
			pendingLedgerData = null;
			pixelEditIndices.Clear();
			pixelEdits.Clear();
			ResetWindowState();
			ledgerReady = true;
			return true;
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanWrite)
			{
				throw new ArgumentException("A writable stream is required.", "stream");
			}
			EnsureLedgerForSerialization();
			if (pendingEdits.Count > 0 && !DispatchPendingEdits())
			{
				throw new InvalidOperationException("Could not flush pending prop edits before serialization.");
			}
			if (propLedger == null || copyLedgerToBufferKernel < 0)
			{
				throw new InvalidOperationException("The prop ledger is not available for serialization.");
			}
			EnsureLedgerSerializationBuffer();
			mapComputeShader.SetTexture(copyLedgerToBufferKernel, Constants.propLedgerID, propLedger);
			mapComputeShader.SetBuffer(copyLedgerToBufferKernel, Constants.propLedgerSerializationID, ledgerSerializationBuffer);
			mapComputeShader.SetInt(Constants.propLedgerSidePixelsID, 2048);
			mapComputeShader.Dispatch(copyLedgerToBufferKernel, 256, 256, 1);
			bool readbackComplete = false;
			uint[] ledgerData = null;
			Exception readbackError = null;
			AsyncGPUReadback.Request(ledgerSerializationBuffer, (AsyncGPUReadbackRequest request) =>
			{
				try
				{
					if (request.hasError)
					{
						readbackError = new InvalidOperationException("The prop ledger readback failed.");
					}
					else
					{
						NativeArray<uint> data = request.GetData<uint>();
						ledgerData = new uint[data.Length];
						data.CopyTo(ledgerData);
					}
				}
				catch (Exception ex)
				{
					readbackError = ex;
				}
				finally
				{
					readbackComplete = true;
				}
			});
			while (!readbackComplete)
			{
				yield return null;
			}
			if (readbackError != null)
			{
				throw readbackError;
			}
			if (ledgerData == null || ledgerData.Length != 4194304)
			{
				throw new InvalidDataException("The prop ledger readback has an invalid size.");
			}
			using BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
			Tools.WriteSerializationMagic(binaryWriter, 80, 82, 80);
			binaryWriter.Write(propMeshes.Count);
			for (int num = 0; num < propMeshes.Count; num++)
			{
				binaryWriter.Write(propMeshes[num].name);
			}
			binaryWriter.Write(4194304);
			byte[] array = new byte[16777216];
			Buffer.BlockCopy(ledgerData, 0, array, 0, 16777216);
			binaryWriter.Write(array);
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			uint[] array = ReadSerializedLedger(stream);
			pendingEdits.Clear();
			pendingLedgerData = array;
			pixelEditIndices.Clear();
			pixelEdits.Clear();
			ResetWindowForLoad();
			yield return null;
		}

		private uint[] ReadSerializedLedger(Stream stream)
		{
			if (stream == null || !stream.CanRead)
			{
				throw new ArgumentException("A readable stream is required.", "stream");
			}
			using BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
			Tools.ReadSerializationMagic(binaryReader, stream, 80, 82, 80, "props section");
			int num = binaryReader.ReadInt32();
			if (num != propMeshes.Count)
			{
				throw new InvalidDataException("Prop type registry count does not match this scene.");
			}
			for (int i = 0; i < num; i++)
			{
				if (!string.Equals(binaryReader.ReadString(), propMeshes[i].name, StringComparison.Ordinal))
				{
					throw new InvalidDataException("Prop type registry order does not match this scene.");
				}
			}
			if (binaryReader.ReadInt32() != 4194304)
			{
				throw new InvalidDataException("Props section contains an invalid ledger size.");
			}
			byte[] array = binaryReader.ReadBytes(16777216);
			if (array.Length != 16777216)
			{
				throw new InvalidDataException("Props section contains a truncated ledger.");
			}
			uint[] array2 = new uint[4194304];
			Buffer.BlockCopy(array, 0, array2, 0, 16777216);
			foreach (uint num2 in array2)
			{
				for (int k = 0; k < 4; k++)
				{
					uint num3 = (num2 >> k * 8) & 0xFF & 0x3F;
					if (num3 > propMeshes.Count || num3 > 63)
					{
						throw new InvalidDataException("Props section contains an unregistered type.");
					}
				}
			}
			if (stream.Position != stream.Length)
			{
				throw new InvalidDataException("Props section contains trailing data.");
			}
			return array2;
		}

		private void ResetWindowForLoad()
		{
			ResetWindowState();
			ledgerReady = false;
		}

		private void ResetWindowState()
		{
			windowReady = false;
			windowSideCells = 0;
			windowOriginX = 0;
			windowOriginZ = 0;
			committedCameraChunk = default;
			propRenderEpoch++;
		}

		public void AddProp(uint2 worldXZCell, EnvironmentMesh prop)
		{
			int x = (int)worldXZCell.x;
			int y = (int)worldXZCell.y;
			if (!(prop == null) && propMeshes.Contains(prop) && IsValidWorldCell(x, y))
			{
				uint packedCell = Cell.Pack(new Vector3Int(x, 0, y));
				QueuePendingEdit(packedCell, PackLane(prop));
			}
		}

		public void RemoveProp(uint2 worldXZCell)
		{
			int x = (int)worldXZCell.x;
			int y = (int)worldXZCell.y;
			if (IsValidWorldCell(x, y))
			{
				uint packedCell = Cell.Pack(new Vector3Int(x, 0, y));
				QueuePendingEdit(packedCell, 0u);
			}
		}

		private void LateUpdate()
		{
			FlushPendingChanges();
			ReleaseAllRetiredRenderBuffers();
			DispatchShadowVisibility();
			SubmitShadowCasters();
		}

		private void Awake()
		{
			if (mapComputeShader != null)
			{
				clearLedgerKernel = FindKernel(mapComputeShader, "ClearLedger");
				applyPropEditsKernel = FindKernel(mapComputeShader, "ApplyPropEdits");
				clearPropTypeCountsKernel = FindKernel(mapComputeShader, "ClearPropTypeCounts");
				countPropRegionKernel = FindKernel(mapComputeShader, "CountPropRegion");
				readPropCellsKernel = FindKernel(mapComputeShader, "ReadPropCells");
				copyLedgerToBufferKernel = FindKernel(mapComputeShader, "CopyLedgerToBuffer");
				copyBufferToLedgerKernel = FindKernel(mapComputeShader, "CopyBufferToLedger");
			}
			if (collisionComputeShader != null)
			{
				applyPropCollisionsKernel = FindKernel(collisionComputeShader, "ApplyPropCollisions");
				applyBerserkPropCollisionsKernel = FindKernel(collisionComputeShader, "ApplyBerserkPropCollisions");
			}
			if (renderComputeShader != null)
			{
				buildRenderRangesKernel = FindKernel(renderComputeShader, "BuildPropRanges");
				writeRenderKernel = FindKernel(renderComputeShader, "WriteProps");
				writeShadowKernel = FindKernel(renderComputeShader, "WriteShadowProps");
				buildDrawArgsKernel = FindKernel(renderComputeShader, "BuildPropDrawArgs");
			}
		}

		private void OnDestroy()
		{
			propLedgerHandle?.Release();
			propLedgerHandle = null;
			heightfieldTextureHandle?.Release();
			heightfieldTextureHandle = null;
			if (propLedger != null)
			{
				propLedger.Release();
				UnityEngine.Object.Destroy(propLedger);
				propLedger = null;
			}
			ReturnPooledBufferAfterGpu(propPixelEditPool, propEditsBuffer);
			propEditsBuffer = null;
			ReturnPooledBufferAfterGpu(propUIntPool, propTypeCountsBuffer);
			propTypeCountsBuffer = null;
			ReturnPooledBufferAfterGpu(propUIntPool, ledgerSerializationBuffer);
			ledgerSerializationBuffer = null;
			ReturnPooledBufferAfterGpu(propTypeConfigPool, propTypeConfigBuffer);
			propTypeConfigBuffer = null;
			ReleaseRenderStates();
			ReleaseAllRetiredRenderBuffers();
		}

		private static int FindKernel(ComputeShader shader, string name)
		{
			try
			{
				return shader.FindKernel(name);
			}
			catch (Exception)
			{
				return -1;
			}
		}

		private bool TryInitializeWindow()
		{
			if (cameraChunkListener == null || !cameraChunkListener.HasCurrentCameraChunk)
			{
				return false;
			}
			int chunkSize = cameraChunkListener.chunkSize;
			int windowRadiusChunks = GetWindowRadiusChunks();
			int num = Mathf.Max(1, 2 * windowRadiusChunks) * chunkSize;
			if (chunkSize < 2 || (chunkSize & 1) != 0 || num <= 0 || num > 1024)
			{
				if (!loggedInvalidWindow)
				{
					loggedInvalidWindow = true;
					Debug.LogError($"[PropChunkManager] Camera listener requires an even chunkSize and a window no larger than {1024} cells per axis. Current window size:{num}");
				}
				return false;
			}
			if (mapComputeShader == null || clearLedgerKernel < 0 || applyPropEditsKernel < 0 || clearPropTypeCountsKernel < 0 || countPropRegionKernel < 0)
			{
				if (!loggedInvalidMapResources)
				{
					loggedInvalidMapResources = true;
					Debug.LogError("[PropChunkManager] Map compute shader resources are missing or invalid.", this);
				}
				return false;
			}
			if (!AreMapFormatsSupported())
			{
				return false;
			}
			Vector2Int currentCameraChunk = cameraChunkListener.CurrentCameraChunk;
			int num2 = (currentCameraChunk.x - windowRadiusChunks) * chunkSize;
			int num3 = (currentCameraChunk.y - windowRadiusChunks) * chunkSize;
			if (windowReady && num != windowSideCells)
			{
				windowReady = false;
			}
			if (windowReady)
			{
				return true;
			}
			windowSideCells = num;
			windowOriginX = num2;
			windowOriginZ = num3;
			committedCameraChunk = currentCameraChunk;
			if (!EnsurePropLedger())
			{
				return false;
			}
			EnsurePropTypeCountsBuffer();
			windowReady = true;
			InitializeLedger();
			if (pendingEdits.Count > 0 && !DispatchPendingEdits())
			{
				windowReady = false;
				return false;
			}
			RecountWindow();
			return true;
		}

		public void FlushPendingChanges()
		{
			if (base.isActiveAndEnabled && !World.isShuttingDown && TryInitializeWindow() && DispatchPendingEdits() && cameraChunkListener.HasCurrentCameraChunk && cameraChunkListener.CurrentCameraChunk != committedCameraChunk)
			{
				ShiftWindow(cameraChunkListener.CurrentCameraChunk);
			}
		}

		private RenderTexture CreateMapTexture(GraphicsFormat format, int side, string name)
		{
			GraphicsFormatUsage usage = GraphicsFormatUsage.Sample | GraphicsFormatUsage.LoadStore;
			if (!TextureFormatSupport.IsSupported("PropChunkManager", name, format, usage, this))
			{
				return null;
			}
			RenderTextureDescriptor renderTextureDescriptor = new RenderTextureDescriptor(side, side, format, 0);
			renderTextureDescriptor.enableRandomWrite = true;
			renderTextureDescriptor.msaaSamples = 1;
			renderTextureDescriptor.sRGB = false;
			RenderTextureDescriptor desc = renderTextureDescriptor;
			try
			{
				RenderTexture renderTexture = new RenderTexture(desc)
				{
					name = name,
					filterMode = FilterMode.Point,
					wrapMode = TextureWrapMode.Clamp
				};
				renderTexture.Create();
				if (renderTexture.IsCreated())
				{
					return renderTexture;
				}
				UnityEngine.Object.Destroy(renderTexture);
			}
			catch (Exception ex)
			{
				Debug.LogError($"[PropChunkManager] Could not create {name} ({format}) map texture: {ex.Message}", this);
			}
			return null;
		}

		private bool EnsurePropLedger()
		{
			if (propLedger != null)
			{
				return true;
			}
			propLedger = CreateMapTexture(GraphicsFormat.R8G8B8A8_UNorm, 2048, "PropLedger");
			if (propLedger == null)
			{
				return false;
			}
			propLedgerHandle = RTHandles.Alloc(propLedger);
			return true;
		}

		private void InitializeLedger()
		{
			if (!ledgerReady)
			{
				ClearLedger();
				ledgerReady = true;
				if (pendingLedgerData != null)
				{
					UploadLedger(pendingLedgerData);
					pendingLedgerData = null;
				}
			}
		}

		private void EnsurePropTypeCountsBuffer()
		{
			if (propTypeCountsBuffer == null || propTypeCountsBuffer.count != 64)
			{
				ReturnPooledBufferAfterGpu(propUIntPool, propTypeCountsBuffer);
				propTypeCountsBuffer = propUIntPool.Rent(64);
				propTypeCountsBuffer.SetData(new uint[64]);
			}
		}

		private void ClearPropTypeCounts()
		{
			if (propTypeCountsBuffer != null && clearPropTypeCountsKernel >= 0)
			{
				mapComputeShader.SetBuffer(clearPropTypeCountsKernel, Constants.propTypeCountsID, propTypeCountsBuffer);
				mapComputeShader.Dispatch(clearPropTypeCountsKernel, 1, 1, 1);
			}
		}

		private void EnsureLedgerSerializationBuffer()
		{
			if (ledgerSerializationBuffer == null || ledgerSerializationBuffer.count != 4194304)
			{
				ReturnPooledBufferAfterGpu(propUIntPool, ledgerSerializationBuffer);
				ledgerSerializationBuffer = propUIntPool.Rent(4194304);
			}
		}

		private void EnsureLedgerForSerialization()
		{
			if (!EnsurePropLedger())
			{
				throw new InvalidOperationException("Could not create the prop ledger.");
			}
			EnsurePropTypeCountsBuffer();
			InitializeLedger();
		}

		private void UploadLedger(uint[] ledgerData)
		{
			if (ledgerData == null || ledgerData.Length != 4194304 || copyBufferToLedgerKernel < 0)
			{
				throw new InvalidDataException("The prop ledger data has an invalid size.");
			}
			EnsureLedgerSerializationBuffer();
			ledgerSerializationBuffer.SetData(ledgerData);
			mapComputeShader.SetBuffer(copyBufferToLedgerKernel, Constants.propLedgerSerializationID, ledgerSerializationBuffer);
			mapComputeShader.SetTexture(copyBufferToLedgerKernel, Constants.propLedgerID, propLedger);
			mapComputeShader.SetInt(Constants.propLedgerSidePixelsID, 2048);
			mapComputeShader.Dispatch(copyBufferToLedgerKernel, 256, 256, 1);
		}

		private bool AreMapFormatsSupported()
		{
			GraphicsFormatUsage usage = GraphicsFormatUsage.Sample | GraphicsFormatUsage.LoadStore;
			GraphicsFormat[] array = new GraphicsFormat[1] { GraphicsFormat.R8G8B8A8_UNorm };
			for (int i = 0; i < array.Length; i++)
			{
				if (!SystemInfo.IsFormatSupported(array[i], usage))
				{
					if (!loggedInvalidMapResources)
					{
						loggedInvalidMapResources = true;
						Debug.LogError($"[PropChunkManager] Graphics format {array[i]} does not support sampled random-write maps.", this);
					}
					return false;
				}
			}
			return true;
		}

		private void ClearLedger()
		{
			if (!(propLedger == null) && !(mapComputeShader == null) && clearLedgerKernel >= 0)
			{
				mapComputeShader.SetTexture(clearLedgerKernel, Constants.propLedgerID, propLedger);
				mapComputeShader.SetInt(Constants.propLedgerSidePixelsID, 2048);
				mapComputeShader.Dispatch(clearLedgerKernel, 256, 256, 1);
			}
		}

		private void ShiftWindow(Vector2Int targetCameraChunk)
		{
			int chunkSize = cameraChunkListener.chunkSize;
			int windowRadiusChunks = GetWindowRadiusChunks();
			int nextOriginX = (targetCameraChunk.x - windowRadiusChunks) * chunkSize;
			int nextOriginZ = (targetCameraChunk.y - windowRadiusChunks) * chunkSize;
			UpdateWindowCounts(nextOriginX, nextOriginZ);
			windowOriginX = nextOriginX;
			windowOriginZ = nextOriginZ;
			committedCameraChunk = targetCameraChunk;
			propRenderEpoch++;
		}

		private int GetWindowRadiusChunks()
		{
			return Mathf.Max(0, Mathf.CeilToInt(cameraChunkListener.chunkRadius));
		}

		private void UpdateWindowCounts(int nextOriginX, int nextOriginZ)
		{
			int num = windowOriginX + windowSideCells;
			int num2 = windowOriginZ + windowSideCells;
			int num3 = nextOriginX + windowSideCells;
			int num4 = nextOriginZ + windowSideCells;
			int num5 = Mathf.Max(windowOriginX, nextOriginX);
			int num6 = Mathf.Max(windowOriginZ, nextOriginZ);
			int num7 = Mathf.Min(num, num3);
			int num8 = Mathf.Min(num2, num4);
			if (num5 >= num7 || num6 >= num8)
			{
				windowOriginX = nextOriginX;
				windowOriginZ = nextOriginZ;
				RecountWindow();
			}
			else
			{
				DispatchRegionDifference(windowOriginX, windowOriginZ, num, num2, num5, num6, num7, num8, -1);
				DispatchRegionDifference(nextOriginX, nextOriginZ, num3, num4, num5, num6, num7, num8, 1);
			}
		}

		private void DispatchRegionDifference(int minX, int minZ, int maxX, int maxZ, int overlapMinX, int overlapMinZ, int overlapMaxX, int overlapMaxZ, int delta)
		{
			DispatchCountRegion(minX, minZ, overlapMinX, maxZ, delta);
			DispatchCountRegion(overlapMaxX, minZ, maxX, maxZ, delta);
			DispatchCountRegion(overlapMinX, minZ, overlapMaxX, overlapMinZ, delta);
			DispatchCountRegion(overlapMinX, overlapMaxZ, overlapMaxX, maxZ, delta);
		}

		private void RecountWindow()
		{
			ClearPropTypeCounts();
			DispatchCountRegion(windowOriginX, windowOriginZ, windowOriginX + windowSideCells, windowOriginZ + windowSideCells, 1);
		}

		private void DispatchCountRegion(int minX, int minZ, int maxX, int maxZ, int delta)
		{
			minX = Mathf.Max(minX, -2048);
			minZ = Mathf.Max(minZ, -2048);
			maxX = Mathf.Min(maxX, 2048);
			maxZ = Mathf.Min(maxZ, 2048);
			if (minX < maxX && minZ < maxZ && !(propLedger == null) && countPropRegionKernel >= 0)
			{
				mapComputeShader.SetTexture(countPropRegionKernel, Constants.propLedgerID, propLedger);
				mapComputeShader.SetBuffer(countPropRegionKernel, Constants.propTypeCountsID, propTypeCountsBuffer);
				mapComputeShader.SetInt(Constants.propLedgerSidePixelsID, 2048);
				mapComputeShader.SetInt(Constants.propLedgerMinXID, -2048);
				mapComputeShader.SetInt(Constants.propLedgerMinZID, -2048);
				mapComputeShader.SetInt(Constants.propRegionMinXID, minX);
				mapComputeShader.SetInt(Constants.propRegionMinZID, minZ);
				mapComputeShader.SetInt(Constants.propRegionMaxXID, maxX);
				mapComputeShader.SetInt(Constants.propRegionMaxZID, maxZ);
				mapComputeShader.SetInt(Constants.propCountDeltaID, delta);
				int num = (maxX - minX + 1) / 2;
				int num2 = (maxZ - minZ + 1) / 2;
				mapComputeShader.Dispatch(countPropRegionKernel, (num + 8 - 1) / 8, (num2 + 8 - 1) / 8, 1);
			}
		}

		private bool DispatchPendingEdits()
		{
			if (pendingEdits.Count == 0)
			{
				return true;
			}
			pixelEditIndices.Clear();
			pixelEdits.Clear();
			for (int i = 0; i < pendingEdits.Count; i++)
			{
				PendingPropEdit pendingPropEdit = pendingEdits[i];
				Vector3Int vector3Int = Cell.Unpack(pendingPropEdit.packedCell);
				QueuePixelEdit(vector3Int.x, vector3Int.z, pendingPropEdit.packedLane);
			}
			if (!DispatchPixelEdits())
			{
				return false;
			}
			pendingEdits.Clear();
			return true;
		}

		private void QueuePendingEdit(uint packedCell, uint packedLane)
		{
			for (int i = 0; i < pendingEdits.Count; i++)
			{
				if (pendingEdits[i].packedCell == packedCell)
				{
					pendingEdits[i] = new PendingPropEdit
					{
						packedCell = packedCell,
						packedLane = packedLane
					};
					return;
				}
			}
			pendingEdits.Add(new PendingPropEdit
			{
				packedCell = packedCell,
				packedLane = packedLane
			});
		}

		private void QueuePixelEdit(int worldX, int worldZ, uint packedLane)
		{
			int num = worldX - -2048;
			int num2 = worldZ - -2048;
			int num3 = num / 2;
			int num4 = num2 / 2;
			int num5 = (num & 1) | ((num2 & 1) << 1);
			ulong key = ((ulong)(uint)num3 << 32) | (uint)num4;
			if (!pixelEditIndices.TryGetValue(key, out var value))
			{
				value = pixelEdits.Count;
				pixelEditIndices.Add(key, value);
				pixelEdits.Add(new PropPixelEdit
				{
					ledgerPixelX = (uint)num3,
					ledgerPixelZ = (uint)num4
				});
			}
			PropPixelEdit edit = pixelEdits[value];
			edit.ledgerLaneMask |= (uint)(1 << num5);
			SetLane(ref edit, num5, packedLane);
			pixelEdits[value] = edit;
		}

		private bool DispatchPixelEdits()
		{
			if (pixelEdits.Count == 0)
			{
				return true;
			}
			if (mapComputeShader == null || applyPropEditsKernel < 0)
			{
				return false;
			}
			EnsureEditBufferCapacity(pixelEdits.Count);
			propEditsBuffer.SetData(pixelEdits);
			mapComputeShader.SetBuffer(applyPropEditsKernel, Constants.propEditsID, propEditsBuffer);
			EnsurePropTypeCountsBuffer();
			mapComputeShader.SetTexture(applyPropEditsKernel, Constants.propLedgerID, propLedger);
			mapComputeShader.SetBuffer(applyPropEditsKernel, Constants.propTypeCountsID, propTypeCountsBuffer);
			mapComputeShader.SetInt(Constants.propEditCountID, pixelEdits.Count);
			mapComputeShader.SetInt(Constants.propWindowSideCellsID, windowSideCells);
			mapComputeShader.SetInt(Constants.propOriginXID, windowOriginX);
			mapComputeShader.SetInt(Constants.propOriginZID, windowOriginZ);
			mapComputeShader.SetInt(Constants.propLedgerSidePixelsID, 2048);
			mapComputeShader.SetInt(Constants.propLedgerMinXID, -2048);
			mapComputeShader.SetInt(Constants.propLedgerMinZID, -2048);
			mapComputeShader.Dispatch(applyPropEditsKernel, (pixelEdits.Count + 64 - 1) / 64, 1, 1);
			propRenderEpoch++;
			return true;
		}

		private void EnsureEditBufferCapacity(int required)
		{
			if (propEditsBuffer == null || propEditsBuffer.count < required)
			{
				ReturnPooledBufferAfterGpu(propPixelEditPool, propEditsBuffer);
				propEditsBuffer = propPixelEditPool.Rent(required);
			}
		}

		private static bool IsValidWorldCell(int worldX, int worldZ)
		{
			if (worldX >= -2048 && worldX <= 2047 && worldZ >= -2048)
			{
				return worldZ <= 2047;
			}
			return false;
		}

		private static bool IsValidPackedCell(uint packedCell)
		{
			Vector3Int vector3Int = Cell.Unpack(packedCell);
			if (vector3Int.y == 0 && IsValidWorldCell(vector3Int.x, vector3Int.z))
			{
				return Cell.Pack(new Vector3Int(vector3Int.x, 0, vector3Int.z)) == packedCell;
			}
			return false;
		}

		private static Vector2 GetPropCellCenter(int worldX, int worldZ, float randomness, float radius)
		{
			uint num = PropCellHash(worldX, worldZ);
			float num2 = PropRandom01(PropHash(num ^ 1));
			float num3 = PropRandom01(PropHash(num ^ 2));
			float num4 = Mathf.Max(0f, 0.5f - radius) * Mathf.Clamp01(randomness);
			return new Vector2((float)worldX + 0.5f + (num2 - 0.5f) * (2f * num4), (float)worldZ + 0.5f + (num3 - 0.5f) * (2f * num4));
		}

		private static uint PropHash(uint value)
		{
			value ^= value >> 17;
			value *= 3982152891u;
			value ^= value >> 11;
			value *= 2890668881u;
			value ^= value >> 15;
			return value;
		}

		private static uint PropCellHash(int worldX, int worldZ)
		{
			return PropHash((uint)((worldX * 1013904223) ^ (worldZ * 22695477)));
		}

		private static float PropRandom01(uint seed)
		{
			return (float)(seed & 0xFFFFFF) * 5.9604645E-08f;
		}

		private int GetTypeId(EnvironmentMesh prop)
		{
			int num = propMeshes.IndexOf(prop);
			if (num < 0 || num >= 63)
			{
				return 0;
			}
			return num + 1;
		}

		private static int GetCollisionType(EnvironmentMesh prop)
		{
			if (!(prop == null))
			{
				return Mathf.Clamp(prop.collisionType, 0, 3);
			}
			return 0;
		}

		private uint PackLane(EnvironmentMesh prop)
		{
			if (prop == null)
			{
				return 0u;
			}
			int collisionType = GetCollisionType(prop);
			return (uint)((GetTypeId(prop) & 0x3F) | ((collisionType & 3) << 6));
		}

		public uint GetProceduralPropLane(EnvironmentMesh prop)
		{
			return PackLane(prop);
		}

		private static void SetLane(ref PropPixelEdit edit, int lane, uint value)
		{
			switch (lane)
			{
			case 0:
				edit.lane0 = value;
				break;
			case 1:
				edit.lane1 = value;
				break;
			case 2:
				edit.lane2 = value;
				break;
			default:
				edit.lane3 = value;
				break;
			}
		}

		private void EnsurePropTypeConfigBuffer()
		{
			if (propTypeConfigBuffer == null || propTypeConfigBuffer.count != 64)
			{
				ReturnPooledBufferAfterGpu(propTypeConfigPool, propTypeConfigBuffer);
				propTypeConfigBuffer = propTypeConfigPool.Rent(64);
				propTypeConfigDirty = true;
			}
			if (!propTypeConfigDirty)
			{
				return;
			}
			Array.Clear(propTypeConfigValues, 0, propTypeConfigValues.Length);
			int num = Mathf.Min((propMeshes != null) ? propMeshes.Count : 0, 63);
			for (int i = 0; i < num; i++)
			{
				EnvironmentMesh environmentMesh = propMeshes[i];
				if (!(environmentMesh == null))
				{
					int collisionType = GetCollisionType(environmentMesh);
					PropCollisionDefinition propCollisionDefinition = collisionDefinitions[collisionType];
					propTypeConfigValues[i + 1] = new PropTypeConfig
					{
						randomnessCollision = new Vector4(Mathf.Clamp01(environmentMesh.randomness), 0f, collisionType, 0f),
						shape = new Vector4(propCollisionDefinition.radius, propCollisionDefinition.height, propCollisionDefinition.baseOffset, 0f)
					};
				}
			}
			propTypeConfigBuffer.SetData(propTypeConfigValues);
			propTypeConfigDirty = false;
		}

		public void ApplyPropCollisions(GAT gat)
		{
			if (!(gat == null) && base.isActiveAndEnabled && !(collisionComputeShader == null) && applyPropCollisionsKernel >= 0 && gat.instanceCount != 0 && !(propLedger == null) && propLedger.IsCreated() && ledgerReady)
			{
				EnsurePropTypeConfigBuffer();
				BlockManager blockManager = World.blockManager;
				float agentRadius = ((blockManager != null) ? blockManager.GpuCapsuleRadius : 0.5f);
				float agentHeight = ((blockManager != null) ? blockManager.GpuCapsuleHeight : 1f);
				float collisionMargin = ((blockManager != null) ? blockManager.GpuCollisionMargin : 0.01f);
				GATSharedCollisionsBerserkBehavior gatSharedCollisionsBerserkBehavior = World.gatSharedCollisionsBerserkBehavior;
				bool num = gatSharedCollisionsBerserkBehavior != null && gatSharedCollisionsBerserkBehavior.HasActiveCollisionPass && applyBerserkPropCollisionsKernel >= 0;
				int num2 = Mathf.Clamp(gat.largeObjectPhysIndex, 0, gat.instanceCount);
				int instanceCount = (num ? num2 : gat.instanceCount);
				ConfigurePropCollisionKernel(applyPropCollisionsKernel, gat, agentRadius, agentHeight, collisionMargin, gatSharedCollisionsBerserkBehavior);
				if (num)
				{
					collisionComputeShader.SetBuffer(applyPropCollisionsKernel, Constants.berserkerHitResultsAppendID, gatSharedCollisionsBerserkBehavior.ActiveResultBuffer);
				}
				DispatchPropCollisionRange(applyPropCollisionsKernel, 0, instanceCount);
				if (num)
				{
					ConfigurePropCollisionKernel(applyBerserkPropCollisionsKernel, gat, agentRadius, agentHeight, collisionMargin, gatSharedCollisionsBerserkBehavior);
					collisionComputeShader.SetBuffer(applyBerserkPropCollisionsKernel, Constants.berserkerHitResultsAppendID, gatSharedCollisionsBerserkBehavior.ActiveResultBuffer);
					DispatchPropCollisionRange(applyBerserkPropCollisionsKernel, num2, gat.instanceCount - num2);
				}
			}
		}

		private void ConfigurePropCollisionKernel(int kernel, GAT gat, float agentRadius, float agentHeight, float collisionMargin, GATSharedCollisionsBerserkBehavior sharedBerserk)
		{
			if (kernel >= 0)
			{
				collisionComputeShader.SetInt(Constants.instanceCountID, gat.instanceCount);
				collisionComputeShader.SetInt(Constants.propLedgerSidePixelsID, 2048);
				collisionComputeShader.SetInt(Constants.propLedgerMinXID, -2048);
				collisionComputeShader.SetInt(Constants.propLedgerMinZID, -2048);
				collisionComputeShader.SetFloat(Constants.capsuleRadiusID, agentRadius);
				collisionComputeShader.SetFloat(Constants.capsuleHeightID, agentHeight);
				collisionComputeShader.SetFloat(Constants.collisionMarginID, collisionMargin);
				collisionComputeShader.SetFloat(Constants.collisionInflateRadiusID, (sharedBerserk != null) ? sharedBerserk.CollisionInflateRadius : 0f);
				collisionComputeShader.SetFloat(Constants.collisionAlignDotMinID, (sharedBerserk != null) ? sharedBerserk.CollisionAlignDotMin : 1f);
				collisionComputeShader.SetFloat(Constants.minHitVelocityID, (sharedBerserk != null) ? sharedBerserk.MinHitVelocity : float.MaxValue);
				collisionComputeShader.SetTexture(kernel, Constants.propLedgerID, propLedger);
				collisionComputeShader.SetBuffer(kernel, Constants.propTypeConfigsID, propTypeConfigBuffer);
				collisionComputeShader.SetBuffer(kernel, Constants.gatInstanceMatricesID, gat.GetInstanceMatricesBuffer());
				collisionComputeShader.SetBuffer(kernel, Constants.gatInstanceVelocitiesID, gat.GetInstanceVelocityBuffer());
				Heightfield heightfield = World.heightfield;
				if (heightfield != null)
				{
					heightfield.BindToComputeShader(collisionComputeShader, kernel);
					return;
				}
				collisionComputeShader.SetInt(Constants.heightfieldMapWidthID, 0);
				collisionComputeShader.SetInt(Constants.heightfieldMapDepthID, 0);
			}
		}

		private void DispatchPropCollisionRange(int kernel, int startIndex, int instanceCount)
		{
			if (kernel >= 0 && instanceCount > 0)
			{
				collisionComputeShader.SetInt(Constants.collisionStartIndexID, startIndex);
				collisionComputeShader.SetInt(Constants.collisionInstanceCountID, instanceCount);
				collisionComputeShader.Dispatch(kernel, (instanceCount + 255) / 256, 1, 1);
			}
		}

		public void GetPropCollisionInstances(List<uint> cells, Action<PropCollisionInstance[]> onResult)
		{
			if (onResult == null)
			{
				return;
			}
			if (!base.isActiveAndEnabled || World.isShuttingDown || readPropCellsKernel < 0 || cells == null || cells.Count == 0)
			{
				onResult(EmptyPropCollisionInstances);
				return;
			}
			FlushPendingChanges();
			if (!windowReady)
			{
				onResult(EmptyPropCollisionInstances);
				return;
			}
			List<uint> validCells = new List<uint>(cells.Count);
			for (int i = 0; i < cells.Count; i++)
			{
				uint num = cells[i];
				if (IsValidPackedCell(num))
				{
					validCells.Add(num);
				}
			}
			if (validCells.Count == 0)
			{
				onResult(EmptyPropCollisionInstances);
				return;
			}
			ComputeBuffer queryCells = propUIntPool.Rent(validCells.Count);
			ComputeBuffer queryResults = propUIntPool.Rent(validCells.Count);
			queryCells.SetData(validCells);
			mapComputeShader.SetBuffer(readPropCellsKernel, Constants.propQueryCellsID, queryCells);
			mapComputeShader.SetBuffer(readPropCellsKernel, Constants.propQueryResultsID, queryResults);
			mapComputeShader.SetTexture(readPropCellsKernel, Constants.propLedgerReadID, propLedger);
			mapComputeShader.SetInt(Constants.propQueryCountID, validCells.Count);
			mapComputeShader.SetInt(Constants.propWindowSideCellsID, windowSideCells);
			mapComputeShader.SetInt(Constants.propOriginXID, windowOriginX);
			mapComputeShader.SetInt(Constants.propOriginZID, windowOriginZ);
			mapComputeShader.SetInt(Constants.propLedgerSidePixelsID, 2048);
			mapComputeShader.SetInt(Constants.propLedgerMinXID, -2048);
			mapComputeShader.SetInt(Constants.propLedgerMinZID, -2048);
			mapComputeShader.Dispatch(readPropCellsKernel, (validCells.Count + 64 - 1) / 64, 1, 1);
			AsyncGPUReadback.Request(queryResults, (AsyncGPUReadbackRequest request) =>
			{
				try
				{
					if (request.hasError)
					{
						onResult(EmptyPropCollisionInstances);
					}
					else
					{
						NativeArray<uint> data = request.GetData<uint>();
						List<PropCollisionInstance> list = new List<PropCollisionInstance>();
						Heightfield heightfield = World.heightfield;
						int num2 = Mathf.Min(data.Length, validCells.Count);
						for (int j = 0; j < num2; j++)
						{
							if (TryBuildCollisionInstance(validCells[j], data[j], heightfield, out var instance))
							{
								list.Add(instance);
							}
						}
						onResult((list.Count == 0) ? EmptyPropCollisionInstances : list.ToArray());
					}
				}
				finally
				{
					propUIntPool.Return(queryCells);
					propUIntPool.Return(queryResults);
				}
			});
		}

		public void GetPropCollisionInstances(List<uint> cells, EnvironmentMesh[] propFilter, Action<PropCollisionInstance[]> onResult)
		{
			if (onResult == null)
			{
				return;
			}
			if (propFilter == null || propFilter.Length == 0)
			{
				onResult(EmptyPropCollisionInstances);
				return;
			}
			GetPropCollisionInstances(cells, (PropCollisionInstance[] candidates) =>
			{
				if (candidates == null || candidates.Length == 0)
				{
					onResult(EmptyPropCollisionInstances);
				}
				else
				{
					PropCollisionInstance[] array = new PropCollisionInstance[candidates.Length];
					int num = 0;
					for (int i = 0; i < candidates.Length; i++)
					{
						if (Array.IndexOf(propFilter, candidates[i].prop) >= 0)
						{
							array[num++] = candidates[i];
						}
					}
					if (num != array.Length)
					{
						Array.Resize(ref array, num);
					}
					onResult(array);
				}
			});
		}

		private bool TryBuildCollisionInstance(uint packedCell, uint packedLane, Heightfield heightfield, out PropCollisionInstance instance)
		{
			instance = default;
			int num = (int)(packedLane & 0x3F);
			int num2 = (int)((packedLane >> 6) & 3);
			if (num <= 0 || num > propMeshes.Count || num2 <= 0 || num2 >= 4 || collisionDefinitions == null || num2 >= collisionDefinitions.Length)
			{
				return false;
			}
			EnvironmentMesh environmentMesh = propMeshes[num - 1];
			if (environmentMesh == null)
			{
				return false;
			}
			PropCollisionDefinition propCollisionDefinition = collisionDefinitions[num2];
			if (propCollisionDefinition.radius <= 0f || propCollisionDefinition.height <= 0f)
			{
				return false;
			}
			Vector3Int vector3Int = Cell.Unpack(packedCell);
			Vector2 propCellCenter = GetPropCellCenter(vector3Int.x, vector3Int.z, environmentMesh.randomness, propCollisionDefinition.radius);
			float num3 = ((heightfield != null) ? heightfield.GetWorldHeight(propCellCenter.x, propCellCenter.y) : 0f);
			num3 += propCollisionDefinition.baseOffset;
			instance = new PropCollisionInstance
			{
				rootPos = new Vector3(propCellCenter.x, num3, propCellCenter.y),
				worldX = vector3Int.x,
				worldZ = vector3Int.z,
				typeIndex = num,
				baseY = num3,
				collisionRadius = propCollisionDefinition.radius,
				collisionHeight = propCollisionDefinition.height,
				prop = environmentMesh
			};
			return true;
		}

		private void EnsureRenderStates()
		{
			int num = ((propMeshes != null) ? propMeshes.Count : 0);
			bool flag = renderStates.Count == num;
			if (flag)
			{
				for (int i = 0; i < num; i++)
				{
					EnvironmentMesh environmentMesh = propMeshes[i];
					RenderTypeState renderTypeState = renderStates[i];
					if (renderTypeState.prop != environmentMesh || renderTypeState.materials.Length != 2)
					{
						flag = false;
						break;
					}
				}
			}
			if (!flag)
			{
				ReleaseRenderStates();
				for (int j = 0; j < num; j++)
				{
					renderStates.Add(CreateRenderState(propMeshes[j]));
				}
				propTypeConfigDirty = true;
				propRenderLodConfigDirty = true;
			}
		}

		private RenderTypeState CreateRenderState(EnvironmentMesh prop)
		{
			int num = 2;
			RenderTypeState renderTypeState = new RenderTypeState
			{
				prop = prop,
				materials = new Material[num],
				forwardPasses = new int[num],
				shadowPasses = new int[num],
				forwardProperties = new MaterialPropertyBlock[num],
				shadowProperties = new MaterialPropertyBlock[num]
			};
			for (int i = 0; i < num; i++)
			{
				renderTypeState.forwardProperties[i] = new MaterialPropertyBlock();
				renderTypeState.shadowProperties[i] = new MaterialPropertyBlock();
				InstanceLOD instanceLOD = ((prop?.lods != null && i < prop.lods.Length) ? prop.lods[i] : null);
				if (!(instanceLOD?.material == null))
				{
					Material material = new Material(instanceLOD.material)
					{
						enableInstancing = true
					};
					material.DisableKeyword("HFM_INSTANCING_ENABLED");
					material.EnableKeyword("PROP_EXPLICIT_INSTANCING");
					renderTypeState.materials[i] = material;
					renderTypeState.forwardPasses[i] = Mathf.Max(0, material.FindPass("UniversalForward"));
					renderTypeState.shadowPasses[i] = material.FindPass("ShadowCaster");
				}
			}
			return renderTypeState;
		}

		private static InstanceLOD GetPropLod(EnvironmentMesh prop, int lodIndex)
		{
			if (prop?.lods == null || lodIndex < 0 || lodIndex >= 2 || lodIndex >= prop.lods.Length)
			{
				return null;
			}
			return prop.lods[lodIndex];
		}

		private void ReleaseRenderStates()
		{
			for (int i = 0; i < renderStates.Count; i++)
			{
				RenderTypeState renderTypeState = renderStates[i];
				if (renderTypeState.materials == null)
				{
					continue;
				}
				for (int j = 0; j < renderTypeState.materials.Length; j++)
				{
					if (renderTypeState.materials[j] != null)
					{
						UnityEngine.Object.Destroy(renderTypeState.materials[j]);
					}
				}
			}
			renderStates.Clear();
			ReleaseRenderBuffers();
		}

		private static void ReleaseBufferPair(ComputeBufferPool pool, ComputeBuffer[] pair)
		{
			for (int i = 0; i < pair.Length; i++)
			{
				ReturnPooledBufferAfterGpu(pool, pair[i]);
				pair[i] = null;
			}
		}

		private static void ReturnPooledBufferAfterGpu(ComputeBufferPool pool, ComputeBuffer buffer)
		{
			if (pool == null || buffer == null)
			{
				return;
			}
			Action returnBuffer = () =>
			{
				pool.Return(buffer);
			};
			if (World.bufferRelayoutUtil != null)
			{
				World.bufferRelayoutUtil.ScheduleAfterGpu(returnBuffer);
				return;
			}
			AsyncGPUReadback.Request(buffer, (AsyncGPUReadbackRequest _) =>
			{
				returnBuffer();
			});
		}

		private static bool HasPendingFences(GraphicsFence[] fences, bool[] valid)
		{
			bool result = false;
			for (int i = 0; i < valid.Length; i++)
			{
				if (valid[i])
				{
					if (fences[i].passed)
					{
						valid[i] = false;
					}
					else
					{
						result = true;
					}
				}
			}
			return result;
		}

		private bool HasPendingRenderOutputFence()
		{
			return HasPendingFences(propRenderOutputFences, propRenderOutputFenceValid);
		}

		private void ReleaseRenderAllocationBuffers()
		{
			if (HasPendingRenderOutputFence())
			{
				RetiredRenderBuffers retiredRenderBuffers = new RetiredRenderBuffers
				{
					lodConfigs = propRenderLodConfigBuffer
				};
				for (int i = 0; i < 2; i++)
				{
					retiredRenderBuffers.outputPair[i] = propRenderOutputPair[i];
					retiredRenderBuffers.argsPair[i] = propDrawArgsPair[i];
					retiredRenderBuffers.rangesPair[i] = propRenderRangesPair[i];
					retiredRenderBuffers.cursorsPair[i] = propRenderCursorsPair[i];
					retiredRenderBuffers.shadowOutputPair[i] = propShadowOutputPair[i];
					retiredRenderBuffers.shadowArgsPair[i] = propShadowArgsPair[i];
					retiredRenderBuffers.shadowRangesPair[i] = propShadowRangesPair[i];
					retiredRenderBuffers.shadowCursorsPair[i] = propShadowCursorsPair[i];
					retiredRenderBuffers.outputFences[i] = propRenderOutputFences[i];
					retiredRenderBuffers.outputFenceValid[i] = propRenderOutputFenceValid[i];
				}
				if (retiredRenderBuffers.outputPair[0] != null || retiredRenderBuffers.outputPair[1] != null || retiredRenderBuffers.argsPair[0] != null || retiredRenderBuffers.argsPair[1] != null || retiredRenderBuffers.rangesPair[0] != null || retiredRenderBuffers.rangesPair[1] != null || retiredRenderBuffers.cursorsPair[0] != null || retiredRenderBuffers.cursorsPair[1] != null || retiredRenderBuffers.shadowOutputPair[0] != null || retiredRenderBuffers.shadowOutputPair[1] != null || retiredRenderBuffers.shadowArgsPair[0] != null || retiredRenderBuffers.shadowArgsPair[1] != null || retiredRenderBuffers.shadowRangesPair[0] != null || retiredRenderBuffers.shadowRangesPair[1] != null || retiredRenderBuffers.shadowCursorsPair[0] != null || retiredRenderBuffers.shadowCursorsPair[1] != null || retiredRenderBuffers.lodConfigs != null)
				{
					this.retiredRenderBuffers.Add(retiredRenderBuffers);
				}
			}
			else
			{
				ReleaseBufferPair(propRenderInstancePool, propRenderOutputPair);
				ReleaseBufferPair(propDrawArgsPool, propDrawArgsPair);
				ReleaseBufferPair(propRenderRangePool, propRenderRangesPair);
				ReleaseBufferPair(propUIntPool, propRenderCursorsPair);
				ReleaseBufferPair(propRenderInstancePool, propShadowOutputPair);
				ReleaseBufferPair(propDrawArgsPool, propShadowArgsPair);
				ReleaseBufferPair(propRenderRangePool, propShadowRangesPair);
				ReleaseBufferPair(propUIntPool, propShadowCursorsPair);
				ReturnPooledBufferAfterGpu(propRenderLodConfigPool, propRenderLodConfigBuffer);
			}
			for (int j = 0; j < 2; j++)
			{
				propRenderOutputPair[j] = null;
				propDrawArgsPair[j] = null;
				propShadowOutputPair[j] = null;
				propShadowArgsPair[j] = null;
				propRenderOutputFenceValid[j] = false;
			}
			Array.Clear(propRenderRangesPair, 0, propRenderRangesPair.Length);
			Array.Clear(propRenderCursorsPair, 0, propRenderCursorsPair.Length);
			Array.Clear(propShadowRangesPair, 0, propShadowRangesPair.Length);
			Array.Clear(propShadowCursorsPair, 0, propShadowCursorsPair.Length);
			propRenderLodConfigBuffer = null;
			propRenderCapacity = 0;
		}

		private void ReleaseRenderBuffers()
		{
			ReleaseRenderAllocationBuffers();
			propRenderStableOutputIndex = 0;
			propShadowStableOutputIndex = 0;
			propRenderRangeCount = 0;
			propRenderMaxLodCount = 0;
		}

		private void ReleaseRetiredRenderBuffers(RetiredRenderBuffers retired)
		{
			ReleaseBufferPair(propRenderInstancePool, retired.outputPair);
			ReleaseBufferPair(propDrawArgsPool, retired.argsPair);
			ReleaseBufferPair(propRenderRangePool, retired.rangesPair);
			ReleaseBufferPair(propUIntPool, retired.cursorsPair);
			ReleaseBufferPair(propRenderInstancePool, retired.shadowOutputPair);
			ReleaseBufferPair(propDrawArgsPool, retired.shadowArgsPair);
			ReleaseBufferPair(propRenderRangePool, retired.shadowRangesPair);
			ReleaseBufferPair(propUIntPool, retired.shadowCursorsPair);
			ReturnPooledBufferAfterGpu(propRenderLodConfigPool, retired.lodConfigs);
		}

		private void ReleaseAllRetiredRenderBuffers()
		{
			for (int num = this.retiredRenderBuffers.Count - 1; num >= 0; num--)
			{
				RetiredRenderBuffers retiredRenderBuffers = this.retiredRenderBuffers[num];
				if (!HasPendingFences(retiredRenderBuffers.outputFences, retiredRenderBuffers.outputFenceValid))
				{
					ReleaseRetiredRenderBuffers(retiredRenderBuffers);
					this.retiredRenderBuffers.RemoveAt(num);
				}
			}
		}

		private void EnsureRenderLayout()
		{
			int num = ((propMeshes != null) ? propMeshes.Count : 0);
			int num2 = 2;
			int num3 = (num + 1) * num2;
			if (num3 != propRenderRangeCount || num2 != propRenderMaxLodCount)
			{
				ReleaseRenderBuffers();
				propRenderMaxLodCount = num2;
				propRenderRangeCount = num3;
				Array.Resize(ref propDrawArgsTemplates, num3);
				propDrawArgsDirty = true;
				propRenderLodConfigDirty = true;
			}
		}

		private void EnsurePropDrawArgsTemplates()
		{
			if (!propDrawArgsDirty || propDrawArgsPair[0] == null || propDrawArgsPair[1] == null || propShadowArgsPair[0] == null || propShadowArgsPair[1] == null)
			{
				return;
			}
			Array.Clear(propDrawArgsTemplates, 0, propDrawArgsTemplates.Length);
			for (int i = 1; i <= renderStates.Count; i++)
			{
				for (int j = 0; j < 2; j++)
				{
					int num = i * propRenderMaxLodCount + j;
					Mesh mesh = GetPropLod(renderStates[i - 1].prop, j)?.mesh;
					if (!(mesh == null) && mesh.subMeshCount != 0)
					{
						propDrawArgsTemplates[num] = new PropDrawArgs
						{
							indexCountPerInstance = mesh.GetIndexCount(0),
							startIndex = mesh.GetIndexStart(0),
							baseVertexIndex = mesh.GetBaseVertex(0)
						};
					}
				}
			}
			propDrawArgsPair[0].SetData(propDrawArgsTemplates);
			propDrawArgsPair[1].SetData(propDrawArgsTemplates);
			propShadowArgsPair[0].SetData(propDrawArgsTemplates);
			propShadowArgsPair[1].SetData(propDrawArgsTemplates);
			propDrawArgsDirty = false;
		}

		private bool EnsureRenderBuffers(int requiredCapacity)
		{
			requiredCapacity = Mathf.NextPowerOfTwo(Mathf.Max(1, requiredCapacity));
			if (propRenderCapacity >= requiredCapacity && propRenderRangesPair[0] != null && propRenderRangesPair[1] != null && propRenderCursorsPair[0] != null && propRenderCursorsPair[1] != null && propRenderOutputPair[0] != null && propRenderOutputPair[1] != null && propDrawArgsPair[0] != null && propDrawArgsPair[1] != null && propShadowRangesPair[0] != null && propShadowRangesPair[1] != null && propShadowCursorsPair[0] != null && propShadowCursorsPair[1] != null && propShadowOutputPair[0] != null && propShadowOutputPair[1] != null && propShadowArgsPair[0] != null && propShadowArgsPair[1] != null)
			{
				return true;
			}
			ReleaseRenderAllocationBuffers();
			for (int i = 0; i < 2; i++)
			{
				propRenderOutputPair[i] = propRenderInstancePool.Rent(requiredCapacity);
				propDrawArgsPair[i] = propDrawArgsPool.Rent(Mathf.Max(1, propRenderRangeCount));
				propRenderRangesPair[i] = propRenderRangePool.Rent(Mathf.Max(1, propRenderRangeCount));
				propRenderCursorsPair[i] = propUIntPool.Rent(Mathf.Max(1, propRenderRangeCount));
				propShadowOutputPair[i] = propRenderInstancePool.Rent(requiredCapacity);
				propShadowArgsPair[i] = propDrawArgsPool.Rent(Mathf.Max(1, propRenderRangeCount));
				propShadowRangesPair[i] = propRenderRangePool.Rent(Mathf.Max(1, propRenderRangeCount));
				propShadowCursorsPair[i] = propUIntPool.Rent(Mathf.Max(1, propRenderRangeCount));
			}
			propRenderCapacity = requiredCapacity;
			propRenderStableOutputIndex = 0;
			propShadowStableOutputIndex = 0;
			propRenderEpoch++;
			propDrawArgsDirty = true;
			return true;
		}

		private void EnsurePropRenderLodConfigBuffer()
		{
			int num = Mathf.Max(1, propRenderRangeCount);
			if (propRenderLodConfigBuffer == null || propRenderLodConfigBuffer.count != num)
			{
				ReturnPooledBufferAfterGpu(propRenderLodConfigPool, propRenderLodConfigBuffer);
				propRenderLodConfigBuffer = propRenderLodConfigPool.Rent(num);
				propRenderLodConfigDirty = true;
			}
			if (!propRenderLodConfigDirty)
			{
				return;
			}
			if (propRenderLodConfigValues.Length != num)
			{
				Array.Resize(ref propRenderLodConfigValues, num);
			}
			Array.Clear(propRenderLodConfigValues, 0, propRenderLodConfigValues.Length);
			int num2 = ((propMeshes != null) ? propMeshes.Count : 0);
			for (int i = 1; i <= num2; i++)
			{
				EnvironmentMesh environmentMesh = propMeshes[i - 1];
				float num3 = 0f;
				for (int j = 0; j < 2; j++)
				{
					InstanceLOD propLod = GetPropLod(environmentMesh, j);
					float num4 = ((propLod != null) ? Mathf.Max(num3, propLod.maxDistance * viewDistanceMultiplier) : num3);
					int num5 = i * propRenderMaxLodCount + j;
					propRenderLodConfigValues[num5] = new PropRenderLodConfig
					{
						distanceOcclusion = new Vector4(num4, (propLod != null && propLod.enableDepthOcclusion) ? 1f : 0f, (environmentMesh != null) ? Mathf.Max(0f, environmentMesh.minFrustumCullDistance) : 0f, (environmentMesh != null) ? Mathf.Max(0f, environmentMesh.minOcclusionDistance) : 0f),
						offsetValid = new Vector4((environmentMesh != null) ? environmentMesh.occlusionHeightOffset : 0f, (propLod != null) ? 1f : 0f, (environmentMesh != null) ? environmentMesh.frustumCullOffset : 0f, 0f)
					};
					num3 = num4;
				}
			}
			propRenderLodConfigBuffer.SetData(propRenderLodConfigValues);
			propRenderLodConfigDirty = false;
		}

		private void BindRenderKernel(UnsafeCommandBuffer cmd, int kernel, Camera camera, TextureHandle propLedgerTexture, TextureHandle depthTexture, TextureHandle heightfieldTexture, int depthWidth, int depthHeight, bool renderTargetProjectionFlipped, bool bindRanges, bool bindCursors, ComputeBuffer output, ComputeBuffer ranges, ComputeBuffer cursors, int viewPixelMinX, int viewPixelMinZ, int viewPixelWidth, int viewPixelHeight)
		{
			cmd.SetComputeTextureParam(renderComputeShader, kernel, Constants.propLedgerID, propLedgerTexture);
			cmd.SetComputeBufferParam(renderComputeShader, kernel, Constants.propTypeConfigsID, propTypeConfigBuffer);
			cmd.SetComputeBufferParam(renderComputeShader, kernel, Constants.propRenderLodConfigsID, propRenderLodConfigBuffer);
			if (bindRanges)
			{
				cmd.SetComputeBufferParam(renderComputeShader, kernel, Constants.propRenderRangesID, ranges);
			}
			if (bindCursors)
			{
				cmd.SetComputeBufferParam(renderComputeShader, kernel, Constants.propRenderCursorsID, cursors);
			}
			if (output != null)
			{
				cmd.SetComputeBufferParam(renderComputeShader, kernel, Constants.propRenderOutputID, output);
			}
			cmd.SetComputeVectorParam(renderComputeShader, Constants.cameraPositionID, camera.transform.position);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propLedgerSidePixelsID, 2048);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propLedgerMinXID, -2048);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propLedgerMinZID, -2048);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propOriginXID, windowOriginX);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propOriginZID, windowOriginZ);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propViewPixelMinXID, viewPixelMinX);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propViewPixelMinZID, viewPixelMinZ);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propViewPixelWidthID, viewPixelWidth);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propViewPixelHeightID, viewPixelHeight);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propRenderTypeCountID, renderStates.Count);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propRenderMaxLodCountID, propRenderMaxLodCount);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propRenderRangeCountID, propRenderRangeCount);
			cmd.SetComputeIntParam(renderComputeShader, Constants.propRenderCapacityID, propRenderCapacity);
			cmd.SetComputeVectorParam(renderComputeShader, Constants.propRenderOriginID, new Vector4(windowOriginX, windowOriginZ, 0f, 0f));
			cmd.SetComputeFloatParam(renderComputeShader, Constants.propPackedYMinID, 0f);
			cmd.SetComputeFloatParam(renderComputeShader, Constants.propPackedYMaxID, (heightfieldTexture.IsValid() && World.heightfield != null) ? World.heightfield.HeightfieldMaxY : 0f);
			cmd.SetComputeIntParam(renderComputeShader, Constants.enableDepthOcclusionID, depthTexture.IsValid() ? 1 : 0);
			cmd.SetComputeVectorParam(renderComputeShader, Constants.depthTextureSizeID, new Vector4(depthWidth, depthHeight, (depthWidth > 0) ? (1f / (float)depthWidth) : 0f, (depthHeight > 0) ? (1f / (float)depthHeight) : 0f));
			Matrix4x4 gPUViewProjection = ToolUtil.GetGPUViewProjection(camera, renderTargetProjectionFlipped);
			cmd.SetComputeMatrixParam(renderComputeShader, Constants.depthViewProjectionMatrixID, gPUViewProjection);
			cmd.SetComputeMatrixParam(renderComputeShader, Constants.viewProjectionMatrixID, ToolUtil.ExpandGPUViewProjection(gPUViewProjection, new Vector3(1f, Mathf.Max(0f, frustumHeightOffset), 1f)));
			cmd.SetComputeMatrixParam(renderComputeShader, Constants.cameraViewMatrixID, camera.worldToCameraMatrix);
			cmd.SetComputeVectorParam(renderComputeShader, Constants.cameraForwardID, camera.transform.forward);
			if (depthTexture.IsValid())
			{
				cmd.SetComputeTextureParam(renderComputeShader, kernel, Constants.propOcclusionDepthTextureID, depthTexture);
			}
			Heightfield heightfield = World.heightfield;
			bool flag = heightfield != null && heightfield.HeightfieldTexture != null && heightfieldTexture.IsValid();
			cmd.SetComputeIntParam(renderComputeShader, Constants.heightfieldMapWidthID, flag ? heightfield.MapWidth : 0);
			cmd.SetComputeIntParam(renderComputeShader, Constants.heightfieldMapDepthID, flag ? heightfield.MapDepth : 0);
			cmd.SetComputeIntParam(renderComputeShader, Constants.heightfieldMinXID, -2048);
			cmd.SetComputeIntParam(renderComputeShader, Constants.heightfieldMinZID, -2048);
			cmd.SetComputeFloatParam(renderComputeShader, Constants.heightfieldMaxYID, flag ? heightfield.HeightfieldMaxY : 0f);
			if (flag)
			{
				cmd.SetComputeTextureParam(renderComputeShader, kernel, Constants.heightfieldTexID, heightfieldTexture);
			}
		}

		private bool TryGetRenderViewBounds(Camera camera, out int viewPixelMinX, out int viewPixelMinZ, out int viewPixelWidth, out int viewPixelHeight)
		{
			viewPixelMinX = 0;
			viewPixelMinZ = 0;
			viewPixelWidth = 0;
			viewPixelHeight = 0;
			if (camera == null || windowSideCells <= 0 || !Tools.IsFinite(camera.nearClipPlane) || !Tools.IsFinite(camera.farClipPlane))
			{
				return false;
			}
			float num = Mathf.Max(0f, camera.nearClipPlane);
			float num2 = Mathf.Max(num, camera.farClipPlane);
			if (num2 <= num)
			{
				return false;
			}
			camera.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), num, Camera.MonoOrStereoscopicEye.Mono, renderNearFrustumCorners);
			camera.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), num2, Camera.MonoOrStereoscopicEye.Mono, renderFarFrustumCorners);
			float minX = float.PositiveInfinity;
			float maxX = float.NegativeInfinity;
			float minZ = float.PositiveInfinity;
			float maxZ = float.NegativeInfinity;
			for (int i = 0; i < 4; i++)
			{
				AccumulateRenderCorner(camera, renderNearFrustumCorners[i], ref minX, ref maxX, ref minZ, ref maxZ);
				AccumulateRenderCorner(camera, renderFarFrustumCorners[i], ref minX, ref maxX, ref minZ, ref maxZ);
			}
			if (!Tools.IsFinite(minX) || !Tools.IsFinite(maxX) || !Tools.IsFinite(minZ) || !Tools.IsFinite(maxZ))
			{
				return false;
			}
			int value = Mathf.FloorToInt(minX);
			int value2 = Mathf.CeilToInt(maxX);
			int value3 = Mathf.FloorToInt(minZ);
			int value4 = Mathf.CeilToInt(maxZ);
			int a = windowOriginX + windowSideCells;
			int a2 = windowOriginZ + windowSideCells;
			int num3 = Mathf.Max(windowOriginX, -2048);
			int num4 = Mathf.Min(a, 2048);
			int num5 = Mathf.Max(windowOriginZ, -2048);
			int num6 = Mathf.Min(a2, 2048);
			if (num3 >= num4 || num5 >= num6)
			{
				return false;
			}
			int num7 = Mathf.Clamp(value, num3, num4);
			int num8 = Mathf.Clamp(value2, num3, num4);
			int num9 = Mathf.Clamp(value3, num5, num6);
			int num10 = Mathf.Clamp(value4, num5, num6);
			if (num7 >= num8 || num9 >= num10)
			{
				return false;
			}
			int num11 = num7 - -2048;
			int num12 = num8 - -2048;
			int num13 = num9 - -2048;
			int num14 = num10 - -2048;
			viewPixelMinX = num11 / 2;
			viewPixelMinZ = num13 / 2;
			int value5 = (num12 + 1) / 2;
			int value6 = (num14 + 1) / 2;
			viewPixelMinX = Mathf.Clamp(viewPixelMinX, 0, 2048);
			viewPixelMinZ = Mathf.Clamp(viewPixelMinZ, 0, 2048);
			value5 = Mathf.Clamp(value5, 0, 2048);
			value6 = Mathf.Clamp(value6, 0, 2048);
			viewPixelWidth = value5 - viewPixelMinX;
			viewPixelHeight = value6 - viewPixelMinZ;
			if (viewPixelWidth > 0)
			{
				return viewPixelHeight > 0;
			}
			return false;
		}

		private static void AccumulateRenderCorner(Camera camera, Vector3 localCorner, ref float minX, ref float maxX, ref float minZ, ref float maxZ)
		{
			Vector3 vector = camera.transform.TransformPoint(localCorner);
			minX = Mathf.Min(minX, vector.x);
			maxX = Mathf.Max(maxX, vector.x);
			minZ = Mathf.Min(minZ, vector.z);
			maxZ = Mathf.Max(maxZ, vector.z);
		}

		private void DispatchRenderForCamera(UnsafeCommandBuffer cmd, Camera camera, TextureHandle propLedgerTexture, TextureHandle depthTexture, TextureHandle heightfieldTexture, int depthWidth, int depthHeight, bool renderTargetProjectionFlipped)
		{
			if (renderComputeShader == null || buildRenderRangesKernel < 0 || writeRenderKernel < 0 || buildDrawArgsKernel < 0 || renderStates.Count == 0)
			{
				return;
			}
			EnsureRenderLayout();
			int requiredCapacity = windowSideCells * windowSideCells;
			if (EnsureRenderBuffers(requiredCapacity))
			{
				EnsurePropTypeConfigBuffer();
				EnsurePropRenderLodConfigBuffer();
				EnsurePropDrawArgsTemplates();
				TryGetRenderViewBounds(camera, out var viewPixelMinX, out var viewPixelMinZ, out var viewPixelWidth, out var viewPixelHeight);
				int num = 1 - propRenderStableOutputIndex;
				ComputeBuffer output = propRenderOutputPair[num];
				ComputeBuffer buffer = propDrawArgsPair[num];
				ComputeBuffer computeBuffer = propRenderRangesPair[num];
				ComputeBuffer computeBuffer2 = propRenderCursorsPair[num];
				cmd.SetComputeBufferParam(renderComputeShader, buildRenderRangesKernel, Constants.propRenderRangesID, computeBuffer);
				cmd.SetComputeBufferParam(renderComputeShader, buildRenderRangesKernel, Constants.propRenderCursorsID, computeBuffer2);
				cmd.SetComputeBufferParam(renderComputeShader, buildRenderRangesKernel, Constants.propTypeCountsID, propTypeCountsBuffer);
				cmd.SetComputeIntParam(renderComputeShader, Constants.propRenderRangeCountID, propRenderRangeCount);
				cmd.SetComputeIntParam(renderComputeShader, Constants.propRenderTypeCountID, renderStates.Count);
				cmd.SetComputeIntParam(renderComputeShader, Constants.propRenderMaxLodCountID, propRenderMaxLodCount);
				cmd.SetComputeIntParam(renderComputeShader, Constants.propRenderCapacityID, propRenderCapacity);
				cmd.DispatchCompute(renderComputeShader, buildRenderRangesKernel, 1, 1, 1);
				BindRenderKernel(cmd, writeRenderKernel, camera, propLedgerTexture, depthTexture, heightfieldTexture, depthWidth, depthHeight, renderTargetProjectionFlipped, bindRanges: true, bindCursors: true, output, computeBuffer, computeBuffer2, viewPixelMinX, viewPixelMinZ, viewPixelWidth, viewPixelHeight);
				if (viewPixelWidth > 0 && viewPixelHeight > 0)
				{
					cmd.DispatchCompute(renderComputeShader, writeRenderKernel, (viewPixelWidth * viewPixelHeight + 63) / 64, 1, 1);
				}
				cmd.SetComputeBufferParam(renderComputeShader, buildDrawArgsKernel, Constants.propRenderRangesID, computeBuffer);
				cmd.SetComputeBufferParam(renderComputeShader, buildDrawArgsKernel, Constants.propRenderCursorsID, computeBuffer2);
				cmd.SetComputeBufferParam(renderComputeShader, buildDrawArgsKernel, Constants.propDrawArgsID, buffer);
				cmd.SetComputeIntParam(renderComputeShader, Constants.propRenderRangeCountID, propRenderRangeCount);
				cmd.DispatchCompute(renderComputeShader, buildDrawArgsKernel, (propRenderRangeCount + 63) / 64, 1, 1);
				propRenderStableOutputIndex = num;
			}
		}

		private void DrawRenderResults(UnsafeCommandBuffer cmd)
		{
			ComputeBuffer computeBuffer = propRenderOutputPair[propRenderStableOutputIndex];
			ComputeBuffer computeBuffer2 = propDrawArgsPair[propRenderStableOutputIndex];
			ComputeBuffer ranges = propRenderRangesPair[propRenderStableOutputIndex];
			ComputeBuffer cursors = propRenderCursorsPair[propRenderStableOutputIndex];
			if (computeBuffer == null || computeBuffer2 == null || propRenderMaxLodCount <= 0)
			{
				return;
			}
			bool flag = false;
			for (int i = 1; i <= renderStates.Count; i++)
			{
				RenderTypeState renderTypeState = renderStates[i - 1];
				if (renderTypeState.prop == null || renderTypeState.prop.lods == null)
				{
					continue;
				}
				for (int j = 0; j < 2; j++)
				{
					if (TryGetRenderDraw(i, j, out var mesh, out var material, out var rangeIndex))
					{
						MaterialPropertyBlock materialPropertyBlock = renderTypeState.forwardProperties[j];
						SetRenderProperties(materialPropertyBlock, computeBuffer, ranges, cursors, i, rangeIndex);
						materialPropertyBlock.SetInt(Constants.instanceOffsetID, 0);
						cmd.DrawMeshInstancedIndirect(mesh, 0, material, renderTypeState.forwardPasses[j], computeBuffer2, rangeIndex * Marshal.SizeOf<PropDrawArgs>(), materialPropertyBlock);
						flag = true;
					}
				}
			}
			if (flag)
			{
				propRenderOutputFences[propRenderStableOutputIndex] = CommandBufferHelpers.GetNativeCommandBuffer(cmd).CreateGraphicsFence(GraphicsFenceType.CPUSynchronisation, SynchronisationStageFlags.AllGPUOperations);
				propRenderOutputFenceValid[propRenderStableOutputIndex] = true;
			}
		}

		private void DispatchShadowVisibility()
		{
			Camera main = Camera.main;
			if (!windowReady || main == null || mainLight == null || renderComputeShader == null || buildRenderRangesKernel < 0 || writeShadowKernel < 0 || buildDrawArgsKernel < 0 || !TryGetShadowBounds(main, out var worldToLocal, out var halfExtents, out var pixelMinX, out var pixelMinZ, out var pixelWidth, out var pixelHeight))
			{
				return;
			}
			EnsureRenderStates();
			EnsureRenderLayout();
			if (renderStates.Count != 0 && EnsureRenderBuffers(windowSideCells * windowSideCells))
			{
				EnsurePropTypeConfigBuffer();
				EnsurePropRenderLodConfigBuffer();
				EnsurePropDrawArgsTemplates();
				int num = 1 - propShadowStableOutputIndex;
				ComputeBuffer buffer = propShadowOutputPair[num];
				ComputeBuffer buffer2 = propShadowArgsPair[num];
				ComputeBuffer buffer3 = propShadowRangesPair[num];
				ComputeBuffer buffer4 = propShadowCursorsPair[num];
				renderComputeShader.SetBuffer(buildRenderRangesKernel, Constants.propRenderRangesID, buffer3);
				renderComputeShader.SetBuffer(buildRenderRangesKernel, Constants.propRenderCursorsID, buffer4);
				renderComputeShader.SetBuffer(buildRenderRangesKernel, Constants.propTypeCountsID, propTypeCountsBuffer);
				renderComputeShader.SetInt(Constants.propRenderRangeCountID, propRenderRangeCount);
				renderComputeShader.SetInt(Constants.propRenderTypeCountID, renderStates.Count);
				renderComputeShader.SetInt(Constants.propRenderMaxLodCountID, propRenderMaxLodCount);
				renderComputeShader.SetInt(Constants.propRenderCapacityID, propRenderCapacity);
				renderComputeShader.Dispatch(buildRenderRangesKernel, 1, 1, 1);
				renderComputeShader.SetTexture(writeShadowKernel, Constants.propLedgerID, propLedger);
				renderComputeShader.SetBuffer(writeShadowKernel, Constants.propTypeConfigsID, propTypeConfigBuffer);
				renderComputeShader.SetBuffer(writeShadowKernel, Constants.propRenderLodConfigsID, propRenderLodConfigBuffer);
				renderComputeShader.SetBuffer(writeShadowKernel, Constants.propRenderRangesID, buffer3);
				renderComputeShader.SetBuffer(writeShadowKernel, Constants.propRenderCursorsID, buffer4);
				renderComputeShader.SetBuffer(writeShadowKernel, Constants.propRenderOutputID, buffer);
				renderComputeShader.SetInt(Constants.propLedgerSidePixelsID, 2048);
				renderComputeShader.SetInt(Constants.propLedgerMinXID, -2048);
				renderComputeShader.SetInt(Constants.propLedgerMinZID, -2048);
				renderComputeShader.SetInt(Constants.propOriginXID, windowOriginX);
				renderComputeShader.SetInt(Constants.propOriginZID, windowOriginZ);
				renderComputeShader.SetInt(Constants.propViewPixelMinXID, pixelMinX);
				renderComputeShader.SetInt(Constants.propViewPixelMinZID, pixelMinZ);
				renderComputeShader.SetInt(Constants.propViewPixelWidthID, pixelWidth);
				renderComputeShader.SetInt(Constants.propViewPixelHeightID, pixelHeight);
				renderComputeShader.SetInt(Constants.propRenderTypeCountID, renderStates.Count);
				renderComputeShader.SetInt(Constants.propRenderMaxLodCountID, propRenderMaxLodCount);
				renderComputeShader.SetInt(Constants.propRenderCapacityID, propRenderCapacity);
				renderComputeShader.SetVector(Constants.cameraPositionID, main.transform.position);
				renderComputeShader.SetMatrix(Constants.shadowOBBWorldToLocalID, worldToLocal);
				renderComputeShader.SetVector(Constants.shadowOBBHalfExtentsID, new Vector4(halfExtents.x, halfExtents.y, halfExtents.z, 0f));
				renderComputeShader.SetFloat(Constants.propPackedYMinID, 0f);
				renderComputeShader.SetFloat(Constants.propPackedYMaxID, (World.heightfield != null) ? World.heightfield.HeightfieldMaxY : 0f);
				Heightfield heightfield = World.heightfield;
				if (heightfield != null)
				{
					heightfield.BindToComputeShader(renderComputeShader, writeShadowKernel);
				}
				else
				{
					renderComputeShader.SetInt(Constants.heightfieldMapWidthID, 0);
					renderComputeShader.SetInt(Constants.heightfieldMapDepthID, 0);
				}
				renderComputeShader.Dispatch(writeShadowKernel, (pixelWidth * pixelHeight + 63) / 64, 1, 1);
				renderComputeShader.SetBuffer(buildDrawArgsKernel, Constants.propRenderRangesID, buffer3);
				renderComputeShader.SetBuffer(buildDrawArgsKernel, Constants.propRenderCursorsID, buffer4);
				renderComputeShader.SetBuffer(buildDrawArgsKernel, Constants.propDrawArgsID, buffer2);
				renderComputeShader.SetInt(Constants.propRenderRangeCountID, propRenderRangeCount);
				renderComputeShader.Dispatch(buildDrawArgsKernel, (propRenderRangeCount + 63) / 64, 1, 1);
				propShadowStableOutputIndex = num;
			}
		}

		private bool TryGetShadowBounds(Camera camera, out Matrix4x4 worldToLocal, out Vector3 halfExtents, out int pixelMinX, out int pixelMinZ, out int pixelWidth, out int pixelHeight)
		{
			worldToLocal = Matrix4x4.identity;
			halfExtents = Vector3.zero;
			pixelMinX = 0;
			pixelMinZ = 0;
			pixelWidth = 0;
			pixelHeight = 0;
			float nearClipPlane = camera.nearClipPlane;
			float num = Mathf.Min(camera.farClipPlane, maxShadowCasterDistance);
			if (num <= nearClipPlane)
			{
				return false;
			}
			camera.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), nearClipPlane, Camera.MonoOrStereoscopicEye.Mono, renderNearFrustumCorners);
			camera.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), num, Camera.MonoOrStereoscopicEye.Mono, renderFarFrustumCorners);
			Quaternion quaternion2 = Quaternion.Inverse(mainLight.rotation);
			Vector3 vector = quaternion2 * camera.transform.TransformPoint(renderNearFrustumCorners[0]);
			Vector3 vector2 = vector;
			for (int i = 0; i < 4; i++)
			{
				Vector3 vector3 = camera.transform.TransformPoint(renderNearFrustumCorners[i]);
				Vector3 vector4 = camera.transform.TransformPoint(renderFarFrustumCorners[i]);
				Vector3 lhs = quaternion2 * vector3;
				Vector3 rhs = quaternion2 * vector4;
				vector = Vector3.Min(vector, Vector3.Min(lhs, rhs));
				vector2 = Vector3.Max(vector2, Vector3.Max(lhs, rhs));
			}
			Vector3 vector5 = (vector + vector2) * 0.5f;
			halfExtents = (vector2 - vector) * 0.5f;
			halfExtents.x += shadowOBBDilate;
			halfExtents.y += shadowOBBDilate;
			halfExtents.z = maxShadowCasterDistance;
			worldToLocal = Matrix4x4.Translate(-vector5) * Matrix4x4.Rotate(quaternion2);
			Matrix4x4 inverse = worldToLocal.inverse;
			float num2 = float.PositiveInfinity;
			float num3 = float.NegativeInfinity;
			float num4 = float.PositiveInfinity;
			float num5 = float.NegativeInfinity;
			for (int j = 0; j < 8; j++)
			{
				Vector3 point = new Vector3(((j & 1) == 0) ? (0f - halfExtents.x) : halfExtents.x, ((j & 2) == 0) ? (0f - halfExtents.y) : halfExtents.y, ((j & 4) == 0) ? (0f - halfExtents.z) : halfExtents.z);
				Vector3 vector6 = inverse.MultiplyPoint3x4(point);
				num2 = Mathf.Min(num2, vector6.x);
				num3 = Mathf.Max(num3, vector6.x);
				num4 = Mathf.Min(num4, vector6.z);
				num5 = Mathf.Max(num5, vector6.z);
			}
			int a = Mathf.Clamp(Mathf.FloorToInt(num2), windowOriginX, windowOriginX + windowSideCells);
			int a2 = Mathf.Clamp(Mathf.CeilToInt(num3), windowOriginX, windowOriginX + windowSideCells);
			int a3 = Mathf.Clamp(Mathf.FloorToInt(num4), windowOriginZ, windowOriginZ + windowSideCells);
			int a4 = Mathf.Clamp(Mathf.CeilToInt(num5), windowOriginZ, windowOriginZ + windowSideCells);
			a = Mathf.Max(a, -2048);
			a3 = Mathf.Max(a3, -2048);
			a2 = Mathf.Min(a2, 2048);
			a4 = Mathf.Min(a4, 2048);
			if (a >= a2 || a3 >= a4)
			{
				return false;
			}
			pixelMinX = (a - -2048) / 2;
			pixelMinZ = (a3 - -2048) / 2;
			int num6 = (a2 - -2048 + 1) / 2;
			int num7 = (a4 - -2048 + 1) / 2;
			pixelWidth = num6 - pixelMinX;
			pixelHeight = num7 - pixelMinZ;
			if (pixelWidth > 0)
			{
				return pixelHeight > 0;
			}
			return false;
		}

		private void SubmitShadowCasters()
		{
			if (propShadowStableOutputIndex < 0 || propShadowStableOutputIndex >= propShadowOutputPair.Length)
			{
				return;
			}
			ComputeBuffer computeBuffer = propShadowOutputPair[propShadowStableOutputIndex];
			ComputeBuffer computeBuffer2 = propShadowArgsPair[propShadowStableOutputIndex];
			ComputeBuffer ranges = propShadowRangesPair[propShadowStableOutputIndex];
			ComputeBuffer cursors = propShadowCursorsPair[propShadowStableOutputIndex];
			if (computeBuffer == null || computeBuffer2 == null || propRenderCapacity <= 0 || propRenderMaxLodCount <= 0)
			{
				return;
			}
			for (int i = 1; i <= renderStates.Count; i++)
			{
				RenderTypeState renderTypeState = renderStates[i - 1];
				if (renderTypeState.prop == null || renderTypeState.prop.lods == null)
				{
					continue;
				}
				for (int j = 0; j < 2; j++)
				{
					InstanceLOD propLod = GetPropLod(renderTypeState.prop, j);
					if (propLod != null && propLod.renderShadows && !(propLod.mesh == null) && !(renderTypeState.materials[j] == null) && renderTypeState.shadowPasses[j] >= 0 && TryGetRenderDraw(i, j, out var _, out var _, out var rangeIndex))
					{
						MaterialPropertyBlock materialPropertyBlock = renderTypeState.shadowProperties[j];
						SetRenderProperties(materialPropertyBlock, computeBuffer, ranges, cursors, i, rangeIndex);
						materialPropertyBlock.SetInt(Constants.instanceOffsetID, 0);
						Graphics.DrawMeshInstancedIndirect(propLod.mesh, 0, renderTypeState.materials[j], PropShadowBounds, computeBuffer2, rangeIndex * Marshal.SizeOf<PropDrawArgs>(), materialPropertyBlock, ShadowCastingMode.ShadowsOnly);
					}
				}
			}
		}

		private bool TryGetRenderDraw(int typeIndex, int lodIndex, out Mesh mesh, out Material material, out int rangeIndex)
		{
			mesh = null;
			material = null;
			rangeIndex = 0;
			if (typeIndex <= 0 || typeIndex > renderStates.Count || lodIndex < 0 || lodIndex >= 2)
			{
				return false;
			}
			rangeIndex = typeIndex * propRenderMaxLodCount + lodIndex;
			if (rangeIndex < 0 || rangeIndex >= propRenderRangeCount)
			{
				return false;
			}
			RenderTypeState renderTypeState = renderStates[typeIndex - 1];
			mesh = GetPropLod(renderTypeState.prop, lodIndex)?.mesh;
			material = renderTypeState.materials[lodIndex];
			if (mesh != null)
			{
				return material != null;
			}
			return false;
		}

		private void SetRenderProperties(MaterialPropertyBlock properties, ComputeBuffer output, ComputeBuffer ranges, ComputeBuffer cursors, int typeIndex, int rangeIndex)
		{
			properties.Clear();
			properties.SetBuffer(Constants.propRenderOutputID, output);
			properties.SetBuffer(Constants.propTypeConfigsID, propTypeConfigBuffer);
			properties.SetBuffer(Constants.propRenderRangesID, ranges);
			properties.SetBuffer(Constants.propRenderCursorsID, cursors);
			properties.SetInt(Constants.propTypeIndexID, typeIndex);
			properties.SetInt(Constants.propRenderRangeIndexID, rangeIndex);
			properties.SetVector(Constants.propRenderOriginID, new Vector4(windowOriginX, windowOriginZ, 0f, 0f));
			properties.SetFloat(Constants.propPackedYMinID, 0f);
			properties.SetFloat(Constants.propPackedYMaxID, (World.heightfield != null) ? World.heightfield.HeightfieldMaxY : 0f);
		}

		public void RenderForCamera(UnsafeCommandBuffer cmd, Camera camera, TextureHandle propLedgerTexture, TextureHandle depthTexture, TextureHandle heightfieldTexture, int depthWidth, int depthHeight, bool renderTargetProjectionFlipped = false)
		{
			if (cmd != null && !(camera == null) && windowReady && propLedgerTexture.IsValid())
			{
				EnsureRenderStates();
				EnsureRenderLayout();
				if (camera.cameraType == CameraType.SceneView)
				{
					DrawRenderResults(cmd);
					return;
				}
				DispatchRenderForCamera(cmd, camera, propLedgerTexture, depthTexture, heightfieldTexture, depthWidth, depthHeight, renderTargetProjectionFlipped);
				DrawRenderResults(cmd);
			}
		}
	}
}
