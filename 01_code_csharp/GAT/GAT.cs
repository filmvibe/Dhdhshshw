using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace GAT
{
	[DefaultExecutionOrder(-10000)]
	public class GAT : MonoBehaviour, IWorldSerializationParticipant
	{
		private sealed class CoreWorldSnapshot
		{
			public ushort nextStableIndex;

			public bool stableIndexWrapped;

			public int templateCount;

			public int[] templateIndices;

			public Handle[] handles;

			public Matrix4x4[] matrices;

			public Vector3[] velocities;

			public byte[] hungers;

			public byte[] healths;
		}

		public enum InstanceFlags
		{
			Movement = 1,
			Collision = 2,
			RigidPush = 3
		}

		public sealed class StructuralDelta
		{
			public bool reallocated;

			public int oldInstanceCount;

			public int newInstanceCount;

			public int newCapacity;

			public ComputeBuffer indexOffsets;

			public readonly List<GATTemplateModifiedRange> newRanges = new List<GATTemplateModifiedRange>();

			public void Reset(bool reallocated, int oldCount, int newCount, int capacity, ComputeBuffer offsets)
			{
				this.reallocated = reallocated;
				oldInstanceCount = oldCount;
				newInstanceCount = newCount;
				newCapacity = capacity;
				indexOffsets = offsets;
				newRanges.Clear();
			}
		}

		private struct DeletedNotification
		{
			public Handle handle;

			public DeletionReason reason;
		}

		private struct PendingFlagCommand
		{
			public Handle handle;

			public uint dirty;

			public uint values;
		}

		private struct ManualRepulsionInsertion
		{
			public Handle handle;

			public Vector3 position;
		}

		private struct ManualRepulsionInsertionData
		{
			public uint physicalIndex;

			public Vector3 position;
		}

		private struct PendingInsert
		{
			public int templateIndex;

			public Matrix4x4[] matrices;

			public Handle[] handles;

			public Faction[] factions;

			public Action<Handle[]> onCreated;
		}

		private const string WorldSerializationSectionId = "gat.core";

		public const int nullFlowFieldIndex = 255;

		public const float ORIGIN_SAMPLE_Y_PADDING = 0.1f;

		public const float ORIGIN_SAMPLE_HORIZ_PADDING = 0.1f;

		[Header("Rendering")]
		[SerializeField]
		private List<GATTemplateEntry> templates = new List<GATTemplateEntry>();

		[SerializeField]
		private ComputeShader lodPrepassComputeShader;

		[SerializeField]
		private float frustumCullRadiusOffset = 1f;

		[Header("Repulsion")]
		[SerializeField]
		private ComputeShader repulsionComputeShader;

		[SerializeField]
		private float smallRepulsionRange = 0.5f;

		[SerializeField]
		private float bigRepulsionRange = 0.9f;

		[SerializeField]
		private float smallToLargeRepulsionMult = 0.25f;

		[SerializeField]
		private float bigToSmallRepulsionMult = 1.5f;

		[SerializeField]
		private float repulsionStrength = 80f;

		[Header("Navigation")]
		[SerializeField]
		private GATApplyNavigationBehavior applyNavigationBehavior;

		[Header("Utility")]
		[SerializeField]
		private ComputeShader setInstanceFlagsShader;

		[SerializeField]
		private Template ghostDummyTemplate;

		[Header("Bunching")]
		[SerializeField]
		private GATBuncher buncher;

		private ComputeBuffer instanceMatricesBuffer;

		private ComputeBuffer velocityBuffer;

		private ComputeBuffer instanceInfoBuffer;

		private ComputeBuffer lastTimeOnGroundBuffer;

		private ComputeBuffer gridCellCounts;

		private ComputeBuffer gridParticleIndices;

		private ComputeBuffer _manualRepulsionInsertionsBuffer;

		private ComputeBuffer _indexOffsetsBuffer;

		private int[] _indexOffsetsScratch = Array.Empty<int>();

		private readonly StructuralDelta _structuralDelta = new StructuralDelta();

		private readonly List<GATTemplateModifiedRange> _deletedRangesScratch = new List<GATTemplateModifiedRange>();

		private readonly List<DeletedNotification> _deletedNotifications = new List<DeletedNotification>();

		private readonly List<PendingFlagCommand> _pendingFlagCmds = new List<PendingFlagCommand>();

		private readonly Dictionary<Handle, int> _pendingFlagMap = new Dictionary<Handle, int>();

		private readonly List<ManualRepulsionInsertion> _manualRepulsionInsertions = new List<ManualRepulsionInsertion>();

		private ComputeBuffer _flagCmdsBuffer;

		private int _setInstanceFlagsKernel = -1;

		private int _setInstanceMatrixKernel = -1;

		private int _ghostTemplateIndex = -1;

		private int _largeObjectPhysIndex;

		private ushort _nextStableIndex;

		private bool _stableIndexWrapped;

		private readonly ushort[] _handleToPhysical = CreateHandleTable();

		private Handle[] _physicalToHandle = new Handle[0];

		private readonly HashSet<Handle> _pendingDeletes = new HashSet<Handle>();

		private readonly Dictionary<Handle, DeletionReason> _pendingDeleteReasons = new Dictionary<Handle, DeletionReason>();

		private bool _templateLayoutDirty = true;

		private int _templateLayoutHash;

		private readonly List<PendingInsert> _pendingInserts = new List<PendingInsert>();

		private const int maxInstancesPerBatch = 500;

		private const int REPULSION_GRID_SIZE = 4096;

		private const int REPULSION_MAX_PER_CELL = 16;

		private const int MAX_MANUAL_REPULSION_INSERTIONS = 65535;

		private int clearKernel = -1;

		private int insertKernel = -1;

		private int manualInsertKernel = -1;

		private int applyKernel = -1;

		private int _appendLODKernel = -1;

		private int _instanceCount;

		public static GAT ActiveInstance { get; private set; }

		public Vector3 sampleJitter => new Vector3(UnityEngine.Random.Range(-0.1f, 0.1f), UnityEngine.Random.Range(0f, 0.1f), UnityEngine.Random.Range(-0.1f, 0.1f));

		public int instanceCount => _instanceCount;

		private int bufferCapacity
		{
			get
			{
				if (instanceMatricesBuffer == null)
				{
					return 0;
				}
				return instanceMatricesBuffer.count;
			}
		}

		public int ghostTemplateIndex => _ghostTemplateIndex;

		public int largeObjectPhysIndex => _largeObjectPhysIndex;

		public float SmallRepulsionRange => smallRepulsionRange;

		public float BigRepulsionRange => bigRepulsionRange;

		public static float maxAirNavTime => 0.06f;

		public static float maxGraceSteepTime => 0.1f;

		public event Action<Handle, DeletionReason> onHandleDeleted;

		public event Action onGATInstanceLayoutChanged;

		public event Action onGATInstanceCountChanged;

		public event Action OnTemplateEntriesLayoutChanged;

		public event Action onBeforeRepulsionApplied;

		public event Action onAfterRepulsionApplied;

		private static ushort[] CreateHandleTable()
		{
			ushort[] array = new ushort[65536];
			Array.Fill(array, ushort.MaxValue);
			return array;
		}

		public ComputeBuffer GetInstanceMatricesBuffer()
		{
			return instanceMatricesBuffer;
		}

		public ComputeBuffer GetInstanceVelocityBuffer()
		{
			return velocityBuffer;
		}

		public ComputeBuffer GetInstanceInfoBuffer()
		{
			return instanceInfoBuffer;
		}

		public ComputeBuffer GetLastTimeOnGroundBuffer()
		{
			return lastTimeOnGroundBuffer;
		}

		public ComputeBuffer GetGridCellCountsBuffer()
		{
			return gridCellCounts;
		}

		public ComputeBuffer GetGridParticleIndicesBuffer()
		{
			return gridParticleIndices;
		}

		public IReadOnlyList<GATTemplateEntry> GetTemplateEntries()
		{
			return templates;
		}

		public void InsertIntoRepulsionField(Handle handle, Vector3 position)
		{
			if (handle.isNull || !IsHandleValid(handle))
			{
				return;
			}
			for (int i = 0; i < _manualRepulsionInsertions.Count; i++)
			{
				if (_manualRepulsionInsertions[i].handle == handle)
				{
					return;
				}
			}
			_manualRepulsionInsertions.Add(new ManualRepulsionInsertion
			{
				handle = handle,
				position = position
			});
		}

		public ushort HandleToPhysical(Handle handle)
		{
			if (handle.stableIndex >= _handleToPhysical.Length)
			{
				return ushort.MaxValue;
			}
			return _handleToPhysical[handle.stableIndex];
		}

		public ushort ResolveHandle(Handle handle)
		{
			if (handle.isNull)
			{
				return ushort.MaxValue;
			}
			if (_pendingDeletes.Contains(handle))
			{
				return ushort.MaxValue;
			}
			return _handleToPhysical[handle.stableIndex];
		}

		public ushort[] ResolveHandles(Handle[] handles)
		{
			ushort[] array = new ushort[handles.Length];
			for (int i = 0; i < handles.Length; i++)
			{
				array[i] = ResolveHandle(handles[i]);
			}
			return array;
		}

		public bool IsHandleValid(Handle handle)
		{
			if (!_pendingDeletes.Contains(handle) && !handle.isNull)
			{
				return _handleToPhysical[handle.stableIndex] != ushort.MaxValue;
			}
			return false;
		}

		public Handle GetHandle(ushort physicalIndex)
		{
			if (physicalIndex >= _physicalToHandle.Length)
			{
				return Handle.Null;
			}
			Handle handle = _physicalToHandle[physicalIndex];
			if (!IsHandleValid(handle))
			{
				return Handle.Null;
			}
			return handle;
		}

		public Handle GetRandomHandle()
		{
			int num = instanceCount;
			if (num == 0)
			{
				return Handle.Null;
			}
			int num2 = UnityEngine.Random.Range(0, num);
			for (int i = 0; i < num; i++)
			{
				Handle handle = _physicalToHandle[i];
				if (!_pendingDeletes.Contains(handle) && num2-- <= 0)
				{
					return handle;
				}
			}
			for (int j = 0; j < num; j++)
			{
				Handle handle2 = _physicalToHandle[j];
				if (!_pendingDeletes.Contains(handle2))
				{
					return handle2;
				}
			}
			return Handle.Null;
		}

		private void NotifyInstanceHandlesChanged()
		{
			onGATInstanceLayoutChanged?.Invoke();
			OnTemplateEntriesLayoutChanged?.Invoke();
		}

		private void NotifyGATCountChanged()
		{
			onGATInstanceCountChanged?.Invoke();
		}

		private void UpdateLargeObjectPhysicalIndex()
		{
			int startIndex = instanceCount;
			for (int i = 0; i < templates.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = templates[i];
				if (gATTemplateEntry != null && gATTemplateEntry.template != null && gATTemplateEntry.template.bigObject)
				{
					startIndex = gATTemplateEntry.startIndex;
					break;
				}
			}
			_largeObjectPhysIndex = startIndex;
		}

		public void NotifyTemplateLayoutChanged()
		{
			RefreshTemplateLayoutIfNeeded(force: true);
		}

		private void RefreshTemplateLayoutIfNeeded(bool force = false)
		{
			int num = ComputeTemplateLayoutHash();
			if (force || _templateLayoutDirty || num != _templateLayoutHash)
			{
				_templateLayoutDirty = false;
				_templateLayoutHash = num;
				ApplyTemplateMaterialSettings();
				World.gatAnimationManager?.SetTargetMaterials();
				OnTemplateEntriesLayoutChanged?.Invoke();
			}
		}

		private int ComputeTemplateLayoutHash()
		{
			int num = 17;
			num = num * 31 + templates.Count;
			for (int i = 0; i < templates.Count; i++)
			{
				Template template = templates[i].template;
				num = num * 31 + ((template != null) ? template.GetInstanceID() : 0);
			}
			return num;
		}

		private void ApplyTemplateMaterialSettings()
		{
			for (int i = 0; i < templates.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = templates[i];
				Template template = gATTemplateEntry.template;
				gATTemplateEntry.ReleaseRuntimeMaterials();
				if (template == null || template.templateMeshes == null)
				{
					continue;
				}
				for (int j = 0; j < template.templateMeshes.Count; j++)
				{
					Template.TemplateMesh templateMesh = template.templateMeshes[j];
					Material material = ((template.material != null) ? new Material(template.material) : null);
					gATTemplateEntry.runtimeMaterials.Add(material);
					if (!(material == null))
					{
						material.enableInstancing = true;
						material.EnableKeyword("_GAT_INSTANCING");
						if (templateMesh != null && templateMesh.highQualityAnimations)
						{
							material.EnableKeyword("_GAT_ANIMATION_TRANSITION");
						}
						else
						{
							material.DisableKeyword("_GAT_ANIMATION_TRANSITION");
						}
						if (templateMesh != null && templateMesh.blendshapeVertexCount > 0)
						{
							material.EnableKeyword("_GAT_BLENDSHAPES");
						}
						else
						{
							material.DisableKeyword("_GAT_BLENDSHAPES");
						}
					}
				}
			}
		}

		private void EnsureTemplateLODBuffersCapacity(int capacity)
		{
			if (capacity > 0)
			{
				for (int i = 0; i < templates.Count; i++)
				{
					Template template = templates[i].template;
					int lodCount = ((!(template != null) || template.templateMeshes == null) ? 1 : template.templateMeshes.Count);
					templates[i].EnsureLODBuffersCapacity(capacity, lodCount);
				}
			}
		}

		public void SetActiveHideHandle(Handle handle)
		{
			Shader.SetGlobalInt(Constants.activeHideHandleID, ResolveHandle(handle));
		}

		private void BindConstantShaderData()
		{
			if (gridCellCounts == null)
			{
				InitializeStaticVariables();
			}
			RefreshTemplateLayoutIfNeeded();
			if (repulsionComputeShader != null)
			{
				repulsionComputeShader.SetFloat(Constants.smallRepulsionRangeID, smallRepulsionRange);
				repulsionComputeShader.SetFloat(Constants.bigRepulsionRangeID, bigRepulsionRange);
				repulsionComputeShader.SetFloat(Constants.smallToLargeRepulsionMultID, smallToLargeRepulsionMult);
				repulsionComputeShader.SetFloat(Constants.bigToSmallRepulsionMultID, bigToSmallRepulsionMult);
				repulsionComputeShader.SetInt(Constants.largeObjectPhysIndexID, _largeObjectPhysIndex);
				repulsionComputeShader.SetFloat(Constants.repulsionStrengthID, repulsionStrength);
				repulsionComputeShader.SetBuffer(clearKernel, Constants.gridCellCountsID, gridCellCounts);
				repulsionComputeShader.SetBuffer(insertKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
				repulsionComputeShader.SetBuffer(insertKernel, Constants.gridCellCountsID, gridCellCounts);
				repulsionComputeShader.SetBuffer(insertKernel, Constants.gridParticleIndicesID, gridParticleIndices);
				repulsionComputeShader.SetBuffer(applyKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
				repulsionComputeShader.SetBuffer(applyKernel, Constants.gridCellCountsID, gridCellCounts);
				repulsionComputeShader.SetBuffer(applyKernel, Constants.gridParticleIndicesID, gridParticleIndices);
				repulsionComputeShader.SetBuffer(applyKernel, Constants.gatInstanceVelocitiesID, velocityBuffer);
				if (manualInsertKernel >= 0)
				{
					repulsionComputeShader.SetBuffer(manualInsertKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
					repulsionComputeShader.SetBuffer(manualInsertKernel, Constants.gridCellCountsID, gridCellCounts);
					repulsionComputeShader.SetBuffer(manualInsertKernel, Constants.gridParticleIndicesID, gridParticleIndices);
				}
			}
			World.gatAnimationManager?.BindShaderData(instanceMatricesBuffer, velocityBuffer, instanceInfoBuffer, lastTimeOnGroundBuffer);
			if (lodPrepassComputeShader != null)
			{
				lodPrepassComputeShader.SetBuffer(_appendLODKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			}
			World.gatUtilities?.BindShaderData(instanceInfoBuffer);
			for (int i = 0; i < templates.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = templates[i];
				for (int j = 0; j < gATTemplateEntry.runtimeMaterials.Count; j++)
				{
					Material material = gATTemplateEntry.runtimeMaterials[j];
					if (material != null)
					{
						material.SetBuffer(Constants.gatInstanceMatricesID, instanceMatricesBuffer);
					}
				}
			}
		}

		private void InitializeStaticVariables()
		{
			gridCellCounts = new ComputeBuffer(4096, 4);
			gridParticleIndices = new ComputeBuffer(65536, 4);
			_manualRepulsionInsertionsBuffer = new ComputeBuffer(65535, 16);
			if (repulsionComputeShader != null)
			{
				clearKernel = repulsionComputeShader.FindKernel("ClearGrid");
				insertKernel = repulsionComputeShader.FindKernel("InsertParticles");
				manualInsertKernel = repulsionComputeShader.FindKernel("InsertManualParticles");
				applyKernel = repulsionComputeShader.FindKernel("ApplyRepulsion");
			}
			if (lodPrepassComputeShader != null)
			{
				_appendLODKernel = lodPrepassComputeShader.FindKernel("AppendLOD");
			}
			if (setInstanceFlagsShader != null)
			{
				_setInstanceFlagsKernel = setInstanceFlagsShader.FindKernel("SetInstanceFlags");
				_setInstanceMatrixKernel = setInstanceFlagsShader.FindKernel("SetInstanceMatrix");
			}
			RefreshTemplateLayoutIfNeeded();
		}

		private void Awake()
		{
			EnsureGhostTemplateRegistered();
			Shader.SetGlobalInt(Constants.possessedIndexID, -1);
			Shader.SetGlobalInt(Constants.activeHideHandleID, 65535);
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("gat.core", this, 100, SaveWorldSerialization, LoadWorldSerialization);
			}
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanWrite)
			{
				throw new ArgumentException("A writable stream is required.", "stream");
			}
			int count = instanceCount;
			CoreWorldSnapshot snapshot = new CoreWorldSnapshot
			{
				nextStableIndex = _nextStableIndex,
				stableIndexWrapped = _stableIndexWrapped,
				templateCount = templates.Count,
				templateIndices = new int[count],
				handles = new Handle[count],
				matrices = new Matrix4x4[count],
				velocities = new Vector3[count],
				hungers = new byte[count],
				healths = new byte[count]
			};
			for (int i = 0; i < count; i++)
			{
				snapshot.templateIndices[i] = GetTemplateIndexFromPhysical((ushort)i);
				snapshot.handles[i] = _physicalToHandle[i];
			}
			if (count > 0)
			{
				if (instanceMatricesBuffer == null || velocityBuffer == null || instanceInfoBuffer == null)
				{
					throw new InvalidOperationException("GAT core buffers are not initialized.");
				}
				int pending = 3;
				Exception readbackError = null;
				Tools.RequestBufferReadback(instanceMatricesBuffer, count * Marshal.SizeOf<Matrix4x4>(), (Matrix4x4[] data) =>
				{
					snapshot.matrices = data;
				}, () =>
				{
					pending--;
				}, (Exception error) =>
				{
					readbackError = error;
				}, "GAT core buffer readback failed.");
				Tools.RequestBufferReadback(velocityBuffer, count * Marshal.SizeOf<Vector3>(), (Vector3[] data) =>
				{
					snapshot.velocities = data;
				}, () =>
				{
					pending--;
				}, (Exception error) =>
				{
					readbackError = error;
				}, "GAT core buffer readback failed.");
				Tools.RequestBufferReadback(instanceInfoBuffer, count * Marshal.SizeOf<GATInstanceInfo>(), (GATInstanceInfo[] data) =>
				{
					for (int j = 0; j < count; j++)
					{
						snapshot.hungers[j] = data[j].hunger;
						snapshot.healths[j] = data[j].health;
					}
				}, () =>
				{
					pending--;
				}, (Exception error) =>
				{
					readbackError = error;
				}, "GAT core buffer readback failed.");
				while (pending > 0)
				{
					yield return null;
				}
				if (readbackError != null)
				{
					throw readbackError;
				}
			}
			WriteCoreSnapshot(stream, snapshot);
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			CoreWorldSnapshot snapshot = ReadCoreSnapshot(stream);
			ApplyCoreSnapshot(snapshot);
			yield break;
		}

		private static void WriteCoreSnapshot(Stream stream, CoreWorldSnapshot snapshot)
		{
			using BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
			Tools.WriteSerializationMagic(binaryWriter, 71, 65, 84);
			binaryWriter.Write(snapshot.nextStableIndex);
			binaryWriter.Write(snapshot.stableIndexWrapped);
			binaryWriter.Write(snapshot.templateIndices.Length);
			binaryWriter.Write(snapshot.templateCount);
			for (int i = 0; i < snapshot.templateIndices.Length; i++)
			{
				binaryWriter.Write(snapshot.handles[i].stableIndex);
				binaryWriter.Write(snapshot.templateIndices[i]);
				Tools.WriteMatrix4x4(binaryWriter, snapshot.matrices[i]);
				Tools.WriteVector3(binaryWriter, snapshot.velocities[i]);
				binaryWriter.Write(snapshot.hungers[i]);
				binaryWriter.Write(snapshot.healths[i]);
			}
		}

		private CoreWorldSnapshot ReadCoreSnapshot(Stream stream)
		{
			if (stream == null || !stream.CanRead)
			{
				throw new ArgumentException("A readable stream is required.", "stream");
			}
			using BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
			Tools.ReadSerializationMagic(binaryReader, stream, 71, 65, 84, "GAT core section");
			CoreWorldSnapshot coreWorldSnapshot = new CoreWorldSnapshot
			{
				nextStableIndex = binaryReader.ReadUInt16(),
				stableIndexWrapped = binaryReader.ReadBoolean()
			};
			int num = binaryReader.ReadInt32();
			int num2 = binaryReader.ReadInt32();
			if (num < 0 || num2 < 0 || num2 != templates.Count)
			{
				throw new InvalidDataException("GAT core template or instance count is incompatible with this scene.");
			}
			coreWorldSnapshot.templateCount = num2;
			coreWorldSnapshot.templateIndices = new int[num];
			coreWorldSnapshot.handles = new Handle[num];
			coreWorldSnapshot.matrices = new Matrix4x4[num];
			coreWorldSnapshot.velocities = new Vector3[num];
			coreWorldSnapshot.hungers = new byte[num];
			coreWorldSnapshot.healths = new byte[num];
			bool[] array = new bool[65536];
			int num3 = -1;
			for (int i = 0; i < num; i++)
			{
				ushort num4 = binaryReader.ReadUInt16();
				int num5 = binaryReader.ReadInt32();
				if (num4 == ushort.MaxValue || array[num4])
				{
					throw new InvalidDataException("GAT core contains a duplicate or reserved handle.");
				}
				if (num5 < 0 || num5 >= templates.Count || num5 < num3)
				{
					throw new InvalidDataException("GAT core contains an invalid physical template order.");
				}
				array[num4] = true;
				num3 = num5;
				coreWorldSnapshot.handles[i] = new Handle
				{
					stableIndex = num4
				};
				coreWorldSnapshot.templateIndices[i] = num5;
				coreWorldSnapshot.matrices[i] = Tools.ReadMatrix4x4(binaryReader);
				coreWorldSnapshot.velocities[i] = Tools.ReadVector3(binaryReader);
				coreWorldSnapshot.hungers[i] = binaryReader.ReadByte();
				coreWorldSnapshot.healths[i] = binaryReader.ReadByte();
				if (coreWorldSnapshot.hungers[i] > 1 || coreWorldSnapshot.healths[i] > 15)
				{
					throw new InvalidDataException("GAT core contains an invalid hunger or health value.");
				}
			}
			if (stream.Position != stream.Length)
			{
				throw new InvalidDataException("GAT core section contains trailing data.");
			}
			return coreWorldSnapshot;
		}

		private void ApplyCoreSnapshot(CoreWorldSnapshot snapshot)
		{
			_pendingInserts.Clear();
			_pendingDeletes.Clear();
			_pendingDeleteReasons.Clear();
			_pendingFlagCmds.Clear();
			_pendingFlagMap.Clear();
			instanceMatricesBuffer?.Release();
			velocityBuffer?.Release();
			instanceInfoBuffer?.Release();
			lastTimeOnGroundBuffer?.Release();
			instanceMatricesBuffer = null;
			velocityBuffer = null;
			instanceInfoBuffer = null;
			lastTimeOnGroundBuffer = null;
			Array.Fill(_handleToPhysical, ushort.MaxValue);
			Array.Clear(_physicalToHandle, 0, _physicalToHandle.Length);
			EnsurePhysicalToHandleCapacity(snapshot.handles.Length);
			int[] array = new int[templates.Count];
			for (int i = 0; i < snapshot.handles.Length; i++)
			{
				int num = snapshot.templateIndices[i];
				array[num]++;
				_physicalToHandle[i] = snapshot.handles[i];
				_handleToPhysical[snapshot.handles[i].stableIndex] = (ushort)i;
			}
			int num2 = 0;
			for (int j = 0; j < templates.Count; j++)
			{
				templates[j].startIndex = num2;
				templates[j].count = array[j];
				num2 += array[j];
			}
			_nextStableIndex = snapshot.nextStableIndex;
			_stableIndexWrapped = snapshot.stableIndexWrapped;
			_instanceCount = snapshot.handles.Length;
			UpdateLargeObjectPhysicalIndex();
			if (_instanceCount > 0)
			{
				int num3 = Mathf.NextPowerOfTwo(Mathf.Max(16, _instanceCount));
				instanceMatricesBuffer = new ComputeBuffer(num3, 64);
				velocityBuffer = new ComputeBuffer(num3, 12);
				instanceInfoBuffer = new ComputeBuffer(num3, 4);
				lastTimeOnGroundBuffer = new ComputeBuffer(num3, 8);
				instanceMatricesBuffer.SetData(snapshot.matrices, 0, 0, _instanceCount);
				velocityBuffer.SetData(snapshot.velocities, 0, 0, _instanceCount);
				GATInstanceInfo[] array2 = new GATInstanceInfo[_instanceCount];
				for (int k = 0; k < _instanceCount; k++)
				{
					int templateIndex = snapshot.templateIndices[k];
					array2[k] = new GATInstanceInfo(byte.MaxValue, GetTemplateDefaultFaction(templateIndex), Vector2.zero, GetTemplateDefaultSpeedIndex(templateIndex), snapshot.hungers[k], snapshot.healths[k], 0);
				}
				instanceInfoBuffer.SetData(array2, 0, 0, _instanceCount);
				lastTimeOnGroundBuffer.SetData(new Vector2[_instanceCount], 0, 0, _instanceCount);
				EnsureTemplateLODBuffersCapacity(num3);
				BindConstantShaderData();
			}
			World.gatAnimationManager?.ResetInstanceState(_instanceCount);
			NotifyInstanceHandlesChanged();
			NotifyGATCountChanged();
		}

		private void OnEnable()
		{
			if (ActiveInstance != null && ActiveInstance != this)
			{
				Debug.LogError("[GAT] Only one active GAT instance is supported.", this);
				base.enabled = false;
			}
			else
			{
				ActiveInstance = this;
			}
		}

		private void OnDisable()
		{
			if (ActiveInstance == this)
			{
				ActiveInstance = null;
			}
		}

		public int GetTemplateIndexFromPhysical(ushort physicalIndex)
		{
			if (templates == null)
			{
				return -1;
			}
			for (int i = 0; i < templates.Count; i++)
			{
				if (templates[i].IsWithinRange(physicalIndex))
				{
					return i;
				}
			}
			return -1;
		}

		public int GetTemplateIndexFromHandle(Handle handle)
		{
			ushort num = ResolveHandle(handle);
			if (num == ushort.MaxValue)
			{
				return -1;
			}
			return GetTemplateIndexFromPhysical(num);
		}

		public Template GetTemplate(int templateIndex)
		{
			if (templates == null)
			{
				return null;
			}
			if (templateIndex < 0 || templateIndex >= templates.Count)
			{
				return null;
			}
			return templates[templateIndex]?.template;
		}

		public Template GetTemplateFromHandle(Handle handle)
		{
			int templateIndexFromHandle = GetTemplateIndexFromHandle(handle);
			if (templateIndexFromHandle == -1)
			{
				return null;
			}
			return templates[templateIndexFromHandle].template;
		}

		public int GetTemplateIndex(Template template)
		{
			if (templates == null || template == null)
			{
				return -1;
			}
			for (int i = 0; i < templates.Count; i++)
			{
				if (templates[i].template == template)
				{
					return i;
				}
			}
			return -1;
		}

		private void EnsureGhostTemplateRegistered()
		{
			if (templates == null)
			{
				templates = new List<GATTemplateEntry>();
			}
			if (ghostDummyTemplate == null)
			{
				_ghostTemplateIndex = -1;
				Debug.LogError("Ghost dummy template is not assigned.");
				return;
			}
			int templateIndex = GetTemplateIndex(ghostDummyTemplate);
			if (templateIndex >= 0)
			{
				_ghostTemplateIndex = templateIndex;
				return;
			}
			templates.Add(new GATTemplateEntry
			{
				template = ghostDummyTemplate
			});
			_ghostTemplateIndex = templates.Count - 1;
			_templateLayoutDirty = true;
		}

		public GATTemplateRanges GetTemplateRanges(Template[] templates)
		{
			if (templates == null)
			{
				return default;
			}
			GATTemplateEntry[] array = new GATTemplateEntry[templates.Length];
			int i;
			for (i = 0; i < templates.Length; i++)
			{
				int num = this.templates.FindIndex((GATTemplateEntry e) => e.template == templates[i]);
				array[i] = ((num >= 0) ? this.templates[num] : null);
			}
			return new GATTemplateRanges
			{
				entries = array
			};
		}

		public GATTemplateRanges GetTemplateRanges(Template template)
		{
			if (template == null)
			{
				return default;
			}
			int num = templates.FindIndex((GATTemplateEntry e) => e.template == template);
			if (num < 0)
			{
				return default;
			}
			return new GATTemplateRanges
			{
				entries = new GATTemplateEntry[1] { templates[num] }
			};
		}

		private void RemapLODRenderBuffers(int oldCount)
		{
			BufferRelayoutUtil bufferRelayoutUtil = World.bufferRelayoutUtil;
			if (bufferRelayoutUtil == null || _indexOffsetsBuffer == null)
			{
				return;
			}
			for (int i = 0; i < templates.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = templates[i];
				int num = Mathf.Min(gATTemplateEntry.lodRenderBuffers.Count, gATTemplateEntry.cachedLodCounts.Count);
				for (int j = 0; j < num; j++)
				{
					int num2 = gATTemplateEntry.cachedLodCounts[j];
					ComputeBuffer computeBuffer = gATTemplateEntry.lodRenderBuffers[j];
					if (num2 > 0 && computeBuffer != null)
					{
						bufferRelayoutUtil.RemapPhysicalIndices(computeBuffer, num2, oldCount, _indexOffsetsBuffer);
					}
				}
				if (gATTemplateEntry.lodPrepassInProgress)
				{
					gATTemplateEntry.lodPrepassInProgress = false;
					gATTemplateEntry.pendingLodReadbacks = 0;
					gATTemplateEntry.lodPrepassEpoch++;
				}
			}
		}

		private void EnsureIndexOffsetsBuffer(int count)
		{
			if (_indexOffsetsScratch.Length < count)
			{
				_indexOffsetsScratch = new int[Mathf.NextPowerOfTwo(Mathf.Max(16, count))];
			}
			ComputeBuffer indexOffsetsBuffer = _indexOffsetsBuffer;
			_indexOffsetsBuffer = new ComputeBuffer(Mathf.NextPowerOfTwo(Mathf.Max(16, count)), 4);
			if (indexOffsetsBuffer != null)
			{
				if (World.bufferRelayoutUtil != null)
				{
					World.bufferRelayoutUtil.ScheduleBufferRelease(indexOffsetsBuffer);
				}
				else
				{
					indexOffsetsBuffer.Release();
				}
			}
		}

		private void FlushDeletedNotifications()
		{
			if (_deletedNotifications.Count != 0)
			{
				for (int i = 0; i < _deletedNotifications.Count; i++)
				{
					DeletedNotification deletedNotification = _deletedNotifications[i];
					onHandleDeleted?.Invoke(deletedNotification.handle, deletedNotification.reason);
				}
				_deletedNotifications.Clear();
			}
		}

		public GATTemplateEntry[] GetGATTemplateEntries(Template[] templates)
		{
			if (templates == null)
			{
				return null;
			}
			GATTemplateEntry[] array = new GATTemplateEntry[templates.Length];
			int i;
			for (i = 0; i < templates.Length; i++)
			{
				int num = this.templates.FindIndex((GATTemplateEntry e) => e.template == templates[i]);
				array[i] = ((num >= 0) ? this.templates[num] : null);
			}
			return array;
		}

		private Handle AllocateHandle()
		{
			if (!_stableIndexWrapped)
			{
				if (_nextStableIndex < ushort.MaxValue)
				{
					return new Handle
					{
						stableIndex = _nextStableIndex++
					};
				}
				_stableIndexWrapped = true;
				_nextStableIndex = 0;
			}
			Debug.LogError("[GAT] Handle index wrapped around. Expensive allocation.");
			HashSet<ushort> hashSet = new HashSet<ushort>(16);
			foreach (PendingInsert pendingInsert in _pendingInserts)
			{
				if (pendingInsert.handles != null)
				{
					Handle[] handles = pendingInsert.handles;
					for (int i = 0; i < handles.Length; i++)
					{
						Handle handle = handles[i];
						hashSet.Add(handle.stableIndex);
					}
				}
			}
			while (_handleToPhysical[_nextStableIndex] != ushort.MaxValue || hashSet.Contains(_nextStableIndex))
			{
				_nextStableIndex++;
				if (_nextStableIndex == ushort.MaxValue)
				{
					_nextStableIndex = 0;
				}
			}
			Handle result = new Handle
			{
				stableIndex = _nextStableIndex
			};
			_nextStableIndex++;
			if (_nextStableIndex == ushort.MaxValue)
			{
				_nextStableIndex = 0;
			}
			return result;
		}

		private Faction GetTemplateDefaultFaction(int templateIndex)
		{
			Template template = GetTemplate(templateIndex);
			if (!(template != null))
			{
				return Faction.UNUSED_1;
			}
			return template.faction;
		}

		private byte GetTemplateDefaultSpeedIndex(int templateIndex)
		{
			Template template = GetTemplate(templateIndex);
			if (!(template != null))
			{
				return 0;
			}
			return template.speedIndex;
		}

		public Handle CreateInstance(Matrix4x4 localToWorldMatrix, int templateIndex, Action<Handle> onCreated)
		{
			Handle handle = AllocateHandle();
			_pendingInserts.Add(new PendingInsert
			{
				templateIndex = templateIndex,
				matrices = new Matrix4x4[1] { localToWorldMatrix },
				handles = new Handle[1] { handle },
				factions = null,
				onCreated = (Handle[] handles) =>
				{
					onCreated?.Invoke((handles != null && handles.Length != 0) ? handles[0] : Handle.Null);
				}
			});
			return handle;
		}

		public Handle[] CreateInstances(Matrix4x4[] localToWorldMatrices, int templateIndex, Action<Handle[]> onCreated = null)
		{
			int num = localToWorldMatrices.Length;
			Handle[] array = new Handle[num];
			for (int i = 0; i < num; i++)
			{
				array[i] = AllocateHandle();
			}
			_pendingInserts.Add(new PendingInsert
			{
				templateIndex = templateIndex,
				matrices = localToWorldMatrices,
				handles = array,
				factions = null,
				onCreated = onCreated
			});
			return array;
		}

		public Handle[] CreateInstances(Matrix4x4[] localToWorldMatrices, int[] templateIndices, Action<Handle[]> onCreated)
		{
			int num = localToWorldMatrices.Length;
			Handle[] array = new Handle[num];
			for (int i = 0; i < num; i++)
			{
				array[i] = AllocateHandle();
			}
			Dictionary<int, (List<Matrix4x4>, List<Handle>)> dictionary = new Dictionary<int, (List<Matrix4x4>, List<Handle>)>();
			for (int j = 0; j < num; j++)
			{
				int key = templateIndices[j];
				if (!dictionary.TryGetValue(key, out var value))
				{
					value = (dictionary[key] = (new List<Matrix4x4>(), new List<Handle>()));
				}
				value.Item1.Add(localToWorldMatrices[j]);
				value.Item2.Add(array[j]);
			}
			foreach (KeyValuePair<int, (List<Matrix4x4>, List<Handle>)> item in dictionary)
			{
				Handle[] handles = item.Value.Item2.ToArray();
				_pendingInserts.Add(new PendingInsert
				{
					templateIndex = item.Key,
					matrices = item.Value.Item1.ToArray(),
					handles = handles,
					factions = null,
					onCreated = ((onCreated != null) ? ((Action<Handle[]>)((Handle[] handlesFromGroup) =>
					{
						onCreated(handlesFromGroup ?? Array.Empty<Handle>());
					})) : null)
				});
			}
			return array;
		}

		public void DeleteInstance(Handle handle)
		{
			DeleteInstance(handle, DeletionReason.NONE);
		}

		public void DeleteInstance(Handle handle, DeletionReason reason)
		{
			DeleteInstances(new Handle[1] { handle }, reason);
		}

		public void DeleteInstances(Handle[] handles)
		{
			DeleteInstances(handles, DeletionReason.NONE);
		}

		public void DeleteInstances(Handle[] handles, DeletionReason reason)
		{
			if (handles == null || handles.Length == 0)
			{
				return;
			}
			HashSet<Handle> hashSet = new HashSet<Handle>();
			for (int i = 0; i < handles.Length; i++)
			{
				Handle item = handles[i];
				if (!item.isNull)
				{
					hashSet.Add(item);
				}
			}
			if (hashSet.Count == 0)
			{
				return;
			}
			HashSet<Handle> hashSet2 = new HashSet<Handle>();
			RemovePendingInsertHandles(hashSet, hashSet2, reason);
			foreach (Handle item2 in hashSet)
			{
				if (!_pendingDeletes.Contains(item2) && !item2.isNull && _handleToPhysical[item2.stableIndex] != ushort.MaxValue)
				{
					_pendingDeletes.Add(item2);
					_pendingDeleteReasons[item2] = reason;
					hashSet2.Add(item2);
				}
			}
			if (hashSet2.Count != 0)
			{
				RemovePendingFlagCommands(hashSet2);
			}
		}

		private void RemovePendingInsertHandles(HashSet<Handle> handlesToDelete, HashSet<Handle> deleted, DeletionReason reason)
		{
			if (_pendingInserts.Count == 0)
			{
				return;
			}
			for (int num = _pendingInserts.Count - 1; num >= 0; num--)
			{
				PendingInsert value = _pendingInserts[num];
				int num2 = ((value.handles != null) ? value.handles.Length : 0);
				if (num2 != 0)
				{
					int num3 = 0;
					for (int i = 0; i < num2; i++)
					{
						if (handlesToDelete.Contains(value.handles[i]))
						{
							_deletedNotifications.Add(new DeletedNotification
							{
								handle = value.handles[i],
								reason = reason
							});
							deleted.Add(value.handles[i]);
						}
						else
						{
							num3++;
						}
					}
					if (num3 != num2)
					{
						if (num3 == 0)
						{
							_pendingInserts.RemoveAt(num);
						}
						else
						{
							Matrix4x4[] array = new Matrix4x4[num3];
							Handle[] array2 = new Handle[num3];
							Faction[] array3 = ((value.factions != null && value.factions.Length == num2) ? new Faction[num3] : value.factions);
							int num4 = 0;
							for (int j = 0; j < num2; j++)
							{
								if (!handlesToDelete.Contains(value.handles[j]))
								{
									array[num4] = value.matrices[j];
									array2[num4] = value.handles[j];
									if (array3 != null && value.factions != null && value.factions.Length == num2)
									{
										array3[num4] = value.factions[j];
									}
									num4++;
								}
							}
							value.matrices = array;
							value.handles = array2;
							value.factions = array3;
							_pendingInserts[num] = value;
						}
					}
				}
			}
		}

		private void RemovePendingFlagCommands(HashSet<Handle> handlesToDelete)
		{
			if (_pendingFlagCmds.Count == 0)
			{
				return;
			}
			_pendingFlagMap.Clear();
			int num = 0;
			for (int i = 0; i < _pendingFlagCmds.Count; i++)
			{
				PendingFlagCommand value = _pendingFlagCmds[i];
				if (!handlesToDelete.Contains(value.handle))
				{
					if (num != i)
					{
						_pendingFlagCmds[num] = value;
					}
					_pendingFlagMap[value.handle] = num;
					num++;
				}
			}
			if (num < _pendingFlagCmds.Count)
			{
				_pendingFlagCmds.RemoveRange(num, _pendingFlagCmds.Count - num);
			}
		}

		private byte GetDefaultSpawnFlowFieldIndex()
		{
			return byte.MaxValue;
		}

		private void WriteInsertedCoreRange(GATTemplateEntry entry, int start, List<Matrix4x4> mats, List<Handle> handles, List<Faction> factions)
		{
			int count = mats.Count;
			if (count > 0)
			{
				Matrix4x4[] array = new Matrix4x4[count];
				for (int i = 0; i < count; i++)
				{
					Matrix4x4 matrix4x = mats[i];
					matrix4x[3, 3] = (int)handles[i].stableIndex;
					array[i] = matrix4x;
				}
				instanceMatricesBuffer.SetData(array, 0, start, count);
				velocityBuffer.SetData(new Vector3[count], 0, start, count);
				byte health = (byte)((entry.template != null) ? entry.template.startHealth : 0);
				byte hunger = (byte)((entry.template != null) ? ((byte)(entry.template.startHungry ? 1u : 0u)) : 0);
				byte speedIndex = (byte)((entry.template != null) ? entry.template.speedIndex : 0);
				GATInstanceInfo[] array2 = new GATInstanceInfo[count];
				for (int j = 0; j < count; j++)
				{
					array2[j] = new GATInstanceInfo(GetDefaultSpawnFlowFieldIndex(), factions[j], Vector2.zero, speedIndex, hunger, health, 0);
				}
				instanceInfoBuffer.SetData(array2, 0, start, count);
				lastTimeOnGroundBuffer.SetData(new Vector2[count], 0, start, count);
			}
		}

		private static void InvokePendingInsertCallbacks(List<(Action<Handle[]> callback, Handle[] handles)> callbacks)
		{
			if (callbacks == null || callbacks.Count == 0)
			{
				return;
			}
			for (int i = 0; i < callbacks.Count; i++)
			{
				Action<Handle[]> item = callbacks[i].callback;
				if (item != null)
				{
					try
					{
						item(callbacks[i].handles ?? Array.Empty<Handle>());
					}
					catch (Exception exception)
					{
						Debug.LogException(exception);
					}
				}
			}
		}

		private void FlushPendingStructuralChanges()
		{
			if (_pendingInserts.Count == 0 && _pendingDeletes.Count == 0)
			{
				return;
			}
			int num = instanceCount;
			int num2 = bufferCapacity;
			List<(Action<Handle[]>, Handle[])> list = new List<(Action<Handle[]>, Handle[])>();
			Dictionary<int, (List<Matrix4x4>, List<Handle>, List<Faction>)> dictionary = new Dictionary<int, (List<Matrix4x4>, List<Handle>, List<Faction>)>();
			foreach (PendingInsert pendingInsert in _pendingInserts)
			{
				bool flag = pendingInsert.templateIndex >= 0 && pendingInsert.templateIndex < templates.Count;
				if (pendingInsert.onCreated != null)
				{
					Handle[] item = ((flag && pendingInsert.handles != null) ? ((Handle[])pendingInsert.handles.Clone()) : Array.Empty<Handle>());
					list.Add((pendingInsert.onCreated, item));
				}
				if (pendingInsert.templateIndex < 0 || pendingInsert.templateIndex >= templates.Count)
				{
					continue;
				}
				if (!dictionary.TryGetValue(pendingInsert.templateIndex, out var value))
				{
					value = (new List<Matrix4x4>(), new List<Handle>(), new List<Faction>());
					dictionary[pendingInsert.templateIndex] = value;
				}
				value.Item1.AddRange(pendingInsert.matrices);
				value.Item2.AddRange(pendingInsert.handles);
				Faction templateDefaultFaction = GetTemplateDefaultFaction(pendingInsert.templateIndex);
				if (pendingInsert.factions == null)
				{
					for (int i = 0; i < pendingInsert.matrices.Length; i++)
					{
						value.Item3.Add(templateDefaultFaction);
					}
				}
				else if (pendingInsert.factions.Length == 1)
				{
					for (int j = 0; j < pendingInsert.matrices.Length; j++)
					{
						value.Item3.Add(pendingInsert.factions[0]);
					}
				}
				else
				{
					value.Item3.AddRange(pendingInsert.factions);
				}
			}
			_pendingInserts.Clear();
			bool[] array = ((num > 0) ? new bool[num] : Array.Empty<bool>());
			int num3 = 0;
			foreach (Handle pendingDelete in _pendingDeletes)
			{
				ushort num4 = _handleToPhysical[pendingDelete.stableIndex];
				if (num4 != ushort.MaxValue)
				{
					int num5 = num4;
					if (num5 < num && !array[num5])
					{
						array[num5] = true;
						num3++;
					}
				}
			}
			if (num3 == 0)
			{
				_pendingDeletes.Clear();
				_pendingDeleteReasons.Clear();
			}
			int[] array2 = new int[templates.Count];
			int num6 = 0;
			for (int k = 0; k < templates.Count; k++)
			{
				GATTemplateEntry gATTemplateEntry = templates[k];
				for (int l = 0; l < gATTemplateEntry.count; l++)
				{
					int num7 = gATTemplateEntry.startIndex + l;
					if (num7 < 0 || num7 >= num || array[num7])
					{
						continue;
					}
					Handle handle = ((num7 < _physicalToHandle.Length) ? _physicalToHandle[num7] : Handle.Null);
					if (!handle.isNull)
					{
						ushort num8 = _handleToPhysical[handle.stableIndex];
						if (num8 != ushort.MaxValue && num8 == num7)
						{
							array2[k]++;
							num6++;
						}
					}
				}
			}
			int[] array3 = new int[templates.Count];
			for (int m = 0; m < templates.Count; m++)
			{
				array3[m] = array2[m];
			}
			int num9 = 0;
			foreach (KeyValuePair<int, (List<Matrix4x4>, List<Handle>, List<Faction>)> item5 in dictionary)
			{
				num9 += item5.Value.Item1.Count;
				array3[item5.Key] += item5.Value.Item1.Count;
			}
			if (num3 == 0 && num9 == 0)
			{
				InvokePendingInsertCallbacks(list);
				return;
			}
			int num10 = num6 + num9;
			bool flag2 = num3 > 0;
			if (!flag2)
			{
				foreach (int key2 in dictionary.Keys)
				{
					for (int n = key2 + 1; n < templates.Count; n++)
					{
						if (templates[n].count > 0)
						{
							flag2 = true;
							break;
						}
					}
					if (flag2)
					{
						break;
					}
				}
			}
			bool flag3 = num10 > num2;
			bool flag4 = flag2 | flag3;
			int[] array4 = new int[templates.Count];
			int num11 = 0;
			for (int num12 = 0; num12 < templates.Count; num12++)
			{
				array4[num12] = num11;
				num11 += array3[num12];
			}
			if (!flag4)
			{
				_structuralDelta.Reset(reallocated: false, num, num10, num2, null);
				foreach (KeyValuePair<int, (List<Matrix4x4>, List<Handle>, List<Faction>)> item6 in dictionary)
				{
					int key = item6.Key;
					if (key >= 0 && key < templates.Count)
					{
						GATTemplateEntry gATTemplateEntry2 = templates[key];
						(List<Matrix4x4>, List<Handle>, List<Faction>) value2 = item6.Value;
						List<Matrix4x4> item2 = value2.Item1;
						List<Handle> item3 = value2.Item2;
						List<Faction> item4 = value2.Item3;
						int num13 = gATTemplateEntry2.startIndex + gATTemplateEntry2.count;
						int count = item2.Count;
						WriteInsertedCoreRange(gATTemplateEntry2, num13, item2, item3, item4);
						EnsurePhysicalToHandleCapacity(num13 + count);
						for (int num14 = 0; num14 < count; num14++)
						{
							int num15 = num13 + num14;
							_handleToPhysical[item3[num14].stableIndex] = (ushort)num15;
							_physicalToHandle[num15] = item3[num14];
						}
						gATTemplateEntry2.count += count;
						_instanceCount += count;
						_structuralDelta.newRanges.Add(new GATTemplateModifiedRange
						{
							templateIndex = key,
							rangeStart = num13,
							rangeLength = count
						});
					}
				}
				int num16 = 0;
				for (int num17 = 0; num17 < templates.Count; num17++)
				{
					templates[num17].startIndex = num16;
					num16 += templates[num17].count;
				}
				EnsureTemplateLODBuffersCapacity(num2);
				UpdateLargeObjectPhysicalIndex();
				World.gatAnimationManager?.SetInstanceCount(instanceCount);
				World.bufferRelayoutUtil?.RaiseRelayout(_structuralDelta);
				NotifyGATCountChanged();
				InvokePendingInsertCallbacks(list);
				return;
			}
			int num18 = (flag3 ? Mathf.NextPowerOfTwo(Mathf.Max(16, num10)) : num2);
			ComputeBuffer computeBuffer = instanceMatricesBuffer;
			ComputeBuffer computeBuffer2 = velocityBuffer;
			ComputeBuffer computeBuffer3 = instanceInfoBuffer;
			ComputeBuffer computeBuffer4 = lastTimeOnGroundBuffer;
			instanceMatricesBuffer = new ComputeBuffer(num18, 64);
			velocityBuffer = new ComputeBuffer(num18, 12);
			instanceInfoBuffer = new ComputeBuffer(num18, 4);
			lastTimeOnGroundBuffer = new ComputeBuffer(num18, 8);
			Handle[] array5 = (Handle[])_physicalToHandle.Clone();
			EnsurePhysicalToHandleCapacity(num18);
			Array.Clear(_physicalToHandle, 0, _physicalToHandle.Length);
			EnsureIndexOffsetsBuffer(Mathf.Max(1, num));
			for (int num19 = 0; num19 < num; num19++)
			{
				_indexOffsetsScratch[num19] = -1;
			}
			_structuralDelta.Reset(reallocated: true, num, num10, num18, _indexOffsetsBuffer);
			_deletedRangesScratch.Clear();
			for (int num20 = 0; num20 < templates.Count; num20++)
			{
				GATTemplateEntry gATTemplateEntry3 = templates[num20];
				int startIndex = gATTemplateEntry3.startIndex;
				int count2 = gATTemplateEntry3.count;
				int num21 = array4[num20];
				int num22 = 0;
				int num23 = -1;
				int num24 = 0;
				for (int num25 = 0; num25 < count2; num25++)
				{
					int num26 = startIndex + num25;
					if (num26 >= 0 && num26 < num && array[num26])
					{
						if (num23 < 0)
						{
							num23 = num26;
							num24 = 0;
						}
						num24++;
						continue;
					}
					if (num23 >= 0)
					{
						_deletedRangesScratch.Add(new GATTemplateModifiedRange
						{
							templateIndex = num20,
							rangeStart = num23,
							rangeLength = num24
						});
						num23 = -1;
						num24 = 0;
					}
					if (num26 < 0 || num26 >= num)
					{
						continue;
					}
					Handle handle2 = ((num26 < array5.Length) ? array5[num26] : Handle.Null);
					if (!handle2.isNull)
					{
						ushort num27 = _handleToPhysical[handle2.stableIndex];
						if (num27 != ushort.MaxValue && num27 == num26)
						{
							int num28 = num21 + num22;
							_indexOffsetsScratch[num26] = num28;
							_physicalToHandle[num28] = handle2;
							num22++;
						}
					}
				}
				if (num23 >= 0)
				{
					_deletedRangesScratch.Add(new GATTemplateModifiedRange
					{
						templateIndex = num20,
						rangeStart = num23,
						rangeLength = num24
					});
				}
				if (dictionary.TryGetValue(num20, out var value3))
				{
					int num29 = num21 + num22;
					int count3 = value3.Item1.Count;
					WriteInsertedCoreRange(gATTemplateEntry3, num29, value3.Item1, value3.Item2, value3.Item3);
					for (int num30 = 0; num30 < count3; num30++)
					{
						_physicalToHandle[num29 + num30] = value3.Item2[num30];
					}
					_structuralDelta.newRanges.Add(new GATTemplateModifiedRange
					{
						templateIndex = num20,
						rangeStart = num29,
						rangeLength = count3
					});
				}
			}
			Array.Fill(_handleToPhysical, ushort.MaxValue);
			for (int num31 = 0; num31 < num10; num31++)
			{
				Handle handle3 = _physicalToHandle[num31];
				if (!handle3.isNull)
				{
					_handleToPhysical[handle3.stableIndex] = (ushort)num31;
				}
			}
			_pendingDeletes.Clear();
			if (num > 0)
			{
				_indexOffsetsBuffer.SetData(_indexOffsetsScratch, 0, 0, num);
				BufferRelayoutUtil bufferRelayoutUtil = World.bufferRelayoutUtil;
				if (bufferRelayoutUtil != null)
				{
					bufferRelayoutUtil.RelayoutStructuredBuffer(computeBuffer, instanceMatricesBuffer, _indexOffsetsBuffer, num, 64);
					bufferRelayoutUtil.RelayoutStructuredBuffer(computeBuffer2, velocityBuffer, _indexOffsetsBuffer, num, 12);
					bufferRelayoutUtil.RelayoutStructuredBuffer(computeBuffer3, instanceInfoBuffer, _indexOffsetsBuffer, num, 4);
					bufferRelayoutUtil.RelayoutStructuredBuffer(computeBuffer4, lastTimeOnGroundBuffer, _indexOffsetsBuffer, num, 8);
				}
				RemapLODRenderBuffers(num);
			}
			if (World.bufferRelayoutUtil != null)
			{
				World.bufferRelayoutUtil.ScheduleBufferRelease(computeBuffer);
				World.bufferRelayoutUtil.ScheduleBufferRelease(computeBuffer2);
				World.bufferRelayoutUtil.ScheduleBufferRelease(computeBuffer3);
				World.bufferRelayoutUtil.ScheduleBufferRelease(computeBuffer4);
			}
			_instanceCount = 0;
			for (int num32 = 0; num32 < templates.Count; num32++)
			{
				templates[num32].startIndex = array4[num32];
				templates[num32].count = array3[num32];
				_instanceCount += array3[num32];
			}
			UpdateLargeObjectPhysicalIndex();
			EnsureTemplateLODBuffersCapacity(num18);
			World.gatAnimationManager?.SetInstanceCount(instanceCount);
			World.bufferRelayoutUtil?.RaiseRelayout(_structuralDelta);
			BindConstantShaderData();
			NotifyInstanceHandlesChanged();
			NotifyGATCountChanged();
			for (int num33 = 0; num33 < _deletedRangesScratch.Count; num33++)
			{
				GATTemplateModifiedRange gATTemplateModifiedRange = _deletedRangesScratch[num33];
				for (int num34 = 0; num34 < gATTemplateModifiedRange.rangeLength; num34++)
				{
					int num35 = gATTemplateModifiedRange.rangeStart + num34;
					Handle handle4 = ((num35 < array5.Length) ? array5[num35] : Handle.Null);
					if (!handle4.isNull)
					{
						_pendingDeleteReasons.TryGetValue(handle4, out var value4);
						_deletedNotifications.Add(new DeletedNotification
						{
							handle = handle4,
							reason = value4
						});
					}
				}
			}
			_pendingDeleteReasons.Clear();
			InvokePendingInsertCallbacks(list);
		}

		private void EnsurePhysicalToHandleCapacity(int required)
		{
			if (_physicalToHandle.Length < required)
			{
				Handle[] array = new Handle[Mathf.NextPowerOfTwo(Mathf.Max(16, required))];
				Array.Copy(_physicalToHandle, array, _physicalToHandle.Length);
				_physicalToHandle = array;
			}
		}

		private void Update()
		{
			FlushPendingStructuralChanges();
			FlushDeletedNotifications();
			RefreshTemplateLayoutIfNeeded();
			World.propChunkManager?.FlushPendingChanges();
			if (instanceCount > 0)
			{
				FlushPendingFlagCommands();
				if ((bool)repulsionComputeShader)
				{
					ApplyRepulsion();
				}
				World.waterManager?.ApplyWaterForces(this);
				GATSharedCollisionsBerserkBehavior gatSharedCollisionsBerserkBehavior = World.gatSharedCollisionsBerserkBehavior;
				bool num = gatSharedCollisionsBerserkBehavior != null && gatSharedCollisionsBerserkBehavior.BeginCollisionPass(this);
				if ((bool)World.blockManager)
				{
					World.blockManager.ApplyBlockCollisions(this);
				}
				World.propChunkManager?.ApplyPropCollisions(this);
				if (num)
				{
					gatSharedCollisionsBerserkBehavior.DispatchAgentHits(this);
					gatSharedCollisionsBerserkBehavior.EndCollisionPass();
				}
				if ((bool)applyNavigationBehavior)
				{
					applyNavigationBehavior.ApplyNavigation(this);
				}
				if ((bool)buncher)
				{
					buncher.ApplyConstraints();
				}
			}
		}

		private void ApplyRepulsion()
		{
			_manualRepulsionInsertions.Clear();
			onBeforeRepulsionApplied?.Invoke();
			repulsionComputeShader.SetFloat(Constants.deltaTimeID, Time.deltaTime);
			repulsionComputeShader.SetInt(Constants.instanceCountID, instanceCount);
			repulsionComputeShader.SetInt(Constants.largeObjectPhysIndexID, _largeObjectPhysIndex);
			repulsionComputeShader.SetVector(Constants.sampleJitterID, sampleJitter);
			int threadGroupsX = 16;
			repulsionComputeShader.Dispatch(clearKernel, threadGroupsX, 1, 1);
			int threadGroupsX2 = (instanceCount + 255) / 256;
			repulsionComputeShader.Dispatch(insertKernel, threadGroupsX2, 1, 1);
			DispatchManualRepulsionInsertions();
			repulsionComputeShader.Dispatch(applyKernel, threadGroupsX2, 1, 1);
			onAfterRepulsionApplied?.Invoke();
			_manualRepulsionInsertions.Clear();
		}

		private void DispatchManualRepulsionInsertions()
		{
			if (manualInsertKernel < 0 || _manualRepulsionInsertions.Count == 0)
			{
				return;
			}
			ManualRepulsionInsertionData[] array = new ManualRepulsionInsertionData[_manualRepulsionInsertions.Count];
			int num = 0;
			for (int i = 0; i < _manualRepulsionInsertions.Count; i++)
			{
				ManualRepulsionInsertion manualRepulsionInsertion = _manualRepulsionInsertions[i];
				ushort num2 = ResolveHandle(manualRepulsionInsertion.handle);
				if (num2 < instanceCount)
				{
					array[num++] = new ManualRepulsionInsertionData
					{
						physicalIndex = num2,
						position = manualRepulsionInsertion.position
					};
				}
			}
			if (num != 0)
			{
				_manualRepulsionInsertionsBuffer.SetData(array, 0, 0, num);
				repulsionComputeShader.SetBuffer(manualInsertKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
				repulsionComputeShader.SetBuffer(manualInsertKernel, Constants.gridCellCountsID, gridCellCounts);
				repulsionComputeShader.SetBuffer(manualInsertKernel, Constants.gridParticleIndicesID, gridParticleIndices);
				repulsionComputeShader.SetBuffer(manualInsertKernel, Constants.manualRepulsionInsertionsID, _manualRepulsionInsertionsBuffer);
				repulsionComputeShader.SetInt(Constants.manualRepulsionCountID, num);
				repulsionComputeShader.Dispatch(manualInsertKernel, (num + 3) / 4, 1, 1);
			}
		}

		private void FlushPendingFlagCommands()
		{
			if (_pendingFlagCmds.Count <= 0 || !(setInstanceFlagsShader != null) || _setInstanceFlagsKernel < 0)
			{
				return;
			}
			uint[] array = new uint[_pendingFlagCmds.Count];
			int num = 0;
			for (int i = 0; i < _pendingFlagCmds.Count; i++)
			{
				PendingFlagCommand pendingFlagCommand = _pendingFlagCmds[i];
				ushort num2 = ResolveHandle(pendingFlagCommand.handle);
				if (num2 != ushort.MaxValue && num2 < instanceCount)
				{
					array[num++] = (uint)(num2 & 0xFFFF) | ((pendingFlagCommand.dirty & 0xFF) << 16) | ((pendingFlagCommand.values & 0xFF) << 24);
				}
			}
			_pendingFlagCmds.Clear();
			_pendingFlagMap.Clear();
			if (num > 0)
			{
				if (_flagCmdsBuffer == null || _flagCmdsBuffer.count < num)
				{
					_flagCmdsBuffer?.Release();
					_flagCmdsBuffer = new ComputeBuffer(Mathf.NextPowerOfTwo(num), 4);
				}
				_flagCmdsBuffer.SetData(array, 0, 0, num);
				setInstanceFlagsShader.SetBuffer(_setInstanceFlagsKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
				setInstanceFlagsShader.SetBuffer(_setInstanceFlagsKernel, Constants.flagCmdsID, _flagCmdsBuffer);
				setInstanceFlagsShader.SetInt(Constants.cmdCountID, num);
				setInstanceFlagsShader.Dispatch(_setInstanceFlagsKernel, (num + 63) / 64, 1, 1);
			}
		}

		public void RenderForCamera(UnsafeCommandBuffer cmd, Camera camera, TextureHandle depthTarget, int pixelWidth, int pixelHeight, bool renderTargetProjectionFlipped = false)
		{
			if (cmd == null || camera == null || instanceCount <= 0)
			{
				return;
			}
			if (lodPrepassComputeShader != null && _appendLODKernel >= 0)
			{
				PerformLODPrepass(cmd, camera, depthTarget, pixelWidth, pixelHeight, renderTargetProjectionFlipped);
			}
			else
			{
				for (int i = 0; i < templates.Count; i++)
				{
					GATTemplateEntry gATTemplateEntry = templates[i];
					int count = gATTemplateEntry.cachedLodCounts.Count;
					if (count != 0)
					{
						for (int j = 0; j < count; j++)
						{
							gATTemplateEntry.cachedLodCounts[j] = 0;
						}
						gATTemplateEntry.cachedLodCounts[0] = gATTemplateEntry.count;
					}
				}
			}
			RenderLODs(cmd);
		}

		private void PerformLODPrepass(UnsafeCommandBuffer cmd, Camera camera, TextureHandle depthTarget, int pixelWidth, int pixelHeight, bool renderTargetProjectionFlipped)
		{
			if (lodPrepassComputeShader == null || instanceMatricesBuffer == null)
			{
				return;
			}
			bool flag = depthTarget.IsValid();
			cmd.SetComputeBufferParam(lodPrepassComputeShader, _appendLODKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			cmd.SetComputeMatrixParam(lodPrepassComputeShader, Constants.viewProjectionMatrixID, ToolUtil.GetGPUViewProjection(camera, renderTargetProjectionFlipped, frustumCullRadiusOffset));
			cmd.SetComputeMatrixParam(lodPrepassComputeShader, Constants.cameraViewMatrixID, camera.worldToCameraMatrix);
			cmd.SetComputeMatrixParam(lodPrepassComputeShader, Constants.depthViewProjectionMatrixID, ToolUtil.GetGPUViewProjection(camera, renderTargetProjectionFlipped));
			cmd.SetComputeVectorParam(lodPrepassComputeShader, Constants.cameraPositionID, camera.transform.position);
			cmd.SetComputeIntParam(lodPrepassComputeShader, Constants.enableDepthOcclusionID, flag ? 1 : 0);
			if (flag)
			{
				cmd.SetComputeTextureParam(lodPrepassComputeShader, _appendLODKernel, Constants.gatOcclusionDepthTextureID, depthTarget);
			}
			for (int i = 0; i < templates.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = templates[i];
				Template template = gATTemplateEntry.template;
				if (template == null || template.templateMeshes == null || gATTemplateEntry.count <= 0 || gATTemplateEntry.lodWriteBuffers.Count == 0 || gATTemplateEntry.lodPrepassInProgress)
				{
					continue;
				}
				cmd.SetComputeFloatParam(lodPrepassComputeShader, Constants.minDistanceToOccludeSqID, template.minOcclusionDistance * template.minOcclusionDistance);
				int num = Mathf.Min(template.templateMeshes.Count, gATTemplateEntry.lodWriteBuffers.Count);
				if (num > 0)
				{
					int threadGroups = (gATTemplateEntry.count + 127) / 128;
					float num2 = 0f;
					for (int j = 0; j < num; j++)
					{
						float num3 = Mathf.Max(0.001f, (template.templateMeshes[j] != null) ? template.templateMeshes[j].distance : 0.001f);
						float num4 = num2 + num3;
						DispatchLODBand(cmd, gATTemplateEntry, gATTemplateEntry.lodWriteBuffers[j], gATTemplateEntry.lodCountBuffers[j], num2 * num2, num4 * num4, threadGroups);
						num2 = num4;
					}
					gATTemplateEntry.lodPrepassInProgress = true;
					gATTemplateEntry.pendingLodReadbacks = num;
					int lodPrepassEpoch = gATTemplateEntry.lodPrepassEpoch;
					while (gATTemplateEntry.tempLodCounts.Count < num)
					{
						gATTemplateEntry.tempLodCounts.Add(0);
					}
					while (gATTemplateEntry.cachedLodCounts.Count < num)
					{
						gATTemplateEntry.cachedLodCounts.Add(0);
					}
					for (int k = 0; k < num; k++)
					{
						gATTemplateEntry.tempLodCounts[k] = -1;
					}
					for (int l = 0; l < num; l++)
					{
						RequestLodCountReadback(cmd, i, l, gATTemplateEntry.lodCountBuffers[l], lodPrepassEpoch);
					}
				}
			}
		}

		private void DispatchLODBand(UnsafeCommandBuffer cmd, GATTemplateEntry entry, ComputeBuffer indicesBuffer, ComputeBuffer countBuffer, float lodMin, float lodMax, int threadGroups)
		{
			cmd.SetBufferCounterValue(indicesBuffer, 0u);
			cmd.SetComputeBufferParam(lodPrepassComputeShader, _appendLODKernel, Constants.gatInstanceIndicesID, indicesBuffer);
			cmd.SetComputeIntParam(lodPrepassComputeShader, Constants.startIndexID, entry.startIndex);
			cmd.SetComputeIntParam(lodPrepassComputeShader, Constants.instanceCountID, entry.count);
			cmd.SetComputeFloatParam(lodPrepassComputeShader, Constants.lodMinID, lodMin);
			cmd.SetComputeFloatParam(lodPrepassComputeShader, Constants.lodMaxID, lodMax);
			cmd.DispatchCompute(lodPrepassComputeShader, _appendLODKernel, threadGroups, 1, 1);
			cmd.CopyCounterValue(indicesBuffer, countBuffer, 0u);
		}

		private void RequestLodCountReadback(UnsafeCommandBuffer cmd, int templateIndex, int lodLevel, ComputeBuffer countBuffer, int epoch)
		{
			NativeArray<uint> countData = new NativeArray<uint>(1, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			cmd.RequestAsyncReadbackIntoNativeArray(ref countData, countBuffer, (AsyncGPUReadbackRequest request) =>
			{
				try
				{
					int count = (int)((!request.hasError) ? countData[0] : 0);
					OnLodCountReady(templateIndex, lodLevel, count, request.hasError, epoch);
				}
				finally
				{
					if (countData.IsCreated)
					{
						countData.Dispose();
					}
				}
			});
		}

		private void OnLodCountReady(int templateIndex, int lodLevel, int count, bool hasError, int epoch)
		{
			if (World.isShuttingDown || templateIndex < 0 || templateIndex >= templates.Count)
			{
				return;
			}
			GATTemplateEntry gATTemplateEntry = templates[templateIndex];
			if (epoch != gATTemplateEntry.lodPrepassEpoch || !gATTemplateEntry.lodPrepassInProgress || lodLevel < 0 || lodLevel >= gATTemplateEntry.tempLodCounts.Count)
			{
				return;
			}
			if (hasError)
			{
				Debug.LogError($"[GAT] AsyncGPUReadback LOD{lodLevel} count failed (template {templateIndex})");
			}
			gATTemplateEntry.tempLodCounts[lodLevel] = count;
			if (--gATTemplateEntry.pendingLodReadbacks <= 0)
			{
				int num = Mathf.Min(gATTemplateEntry.lodWriteBuffers.Count, gATTemplateEntry.lodRenderBuffers.Count);
				for (int i = 0; i < num; i++)
				{
					List<ComputeBuffer> lodWriteBuffers = gATTemplateEntry.lodWriteBuffers;
					int index = i;
					List<ComputeBuffer> lodRenderBuffers = gATTemplateEntry.lodRenderBuffers;
					int index2 = i;
					ComputeBuffer computeBuffer = gATTemplateEntry.lodRenderBuffers[i];
					ComputeBuffer computeBuffer2 = gATTemplateEntry.lodWriteBuffers[i];
					ComputeBuffer computeBuffer3 = (lodWriteBuffers[index] = computeBuffer);
					computeBuffer3 = (lodRenderBuffers[index2] = computeBuffer2);
				}
				int num2 = Mathf.Min(gATTemplateEntry.cachedLodCounts.Count, gATTemplateEntry.tempLodCounts.Count);
				for (int j = 0; j < num2; j++)
				{
					gATTemplateEntry.cachedLodCounts[j] = gATTemplateEntry.tempLodCounts[j];
				}
				gATTemplateEntry.lodPrepassInProgress = false;
			}
		}

		private void RenderLODs(UnsafeCommandBuffer cmd)
		{
			for (int i = 0; i < templates.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = templates[i];
				Template template = gATTemplateEntry.template;
				if (template == null || template.templateMeshes == null)
				{
					continue;
				}
				int num = Mathf.Min(template.templateMeshes.Count, Mathf.Min(gATTemplateEntry.lodRenderBuffers.Count, gATTemplateEntry.cachedLodCounts.Count));
				for (int j = 0; j < num; j++)
				{
					Template.TemplateMesh templateMesh = template.templateMeshes[j];
					if (templateMesh != null && !(templateMesh.mesh == null))
					{
						Material material = ((j < gATTemplateEntry.runtimeMaterials.Count) ? gATTemplateEntry.runtimeMaterials[j] : null);
						if (!(material == null) && gATTemplateEntry.lodRenderBuffers[j] != null && gATTemplateEntry.cachedLodCounts[j] > 0)
						{
							RenderLODBatches(cmd, material, templateMesh.mesh, gATTemplateEntry.lodRenderBuffers[j], gATTemplateEntry.cachedLodCounts[j]);
						}
					}
				}
			}
		}

		private void RenderLODBatches(UnsafeCommandBuffer cmd, Material material, Mesh mesh, ComputeBuffer indicesBuffer, int count)
		{
			if (!(material == null) && !(mesh == null) && indicesBuffer != null && count > 0)
			{
				for (int i = 0; i < count; i += 500)
				{
					int count2 = Mathf.Min(500, count - i);
					MaterialPropertyBlock materialPropertyBlock = new MaterialPropertyBlock();
					materialPropertyBlock.SetBuffer(Constants.gatInstanceIndicesID, indicesBuffer);
					materialPropertyBlock.SetInt(Constants.instanceOffsetID, i);
					cmd.DrawMeshInstancedProcedural(mesh, 0, material, 0, count2, materialPropertyBlock);
				}
			}
		}

		public void SetInstanceVelocity(Handle handle, Vector3 velocity)
		{
			ushort num = ResolveHandle(handle);
			if (num < instanceCount && velocityBuffer != null)
			{
				velocityBuffer.SetData(new Vector3[1] { velocity }, 0, num, 1);
			}
		}

		public void SetInstanceInfo(Handle handle, GATInstanceInfo info)
		{
			ushort num = ResolveHandle(handle);
			if (num < instanceCount && instanceInfoBuffer != null)
			{
				instanceInfoBuffer.SetData(new GATInstanceInfo[1] { info }, 0, num, 1);
			}
		}

		public bool TryGetInstanceInfoImmediate(Handle handle, out GATInstanceInfo info)
		{
			info = default;
			ushort num = ResolveHandle(handle);
			if (num >= instanceCount || instanceInfoBuffer == null)
			{
				return false;
			}
			GATInstanceInfo[] array = new GATInstanceInfo[1];
			instanceInfoBuffer.GetData(array, 0, num, 1);
			info = array[0];
			return true;
		}

		public Matrix4x4? GetInstanceMatrixImmediate(Handle handle)
		{
			ushort num = ResolveHandle(handle);
			if (num >= instanceCount || instanceMatricesBuffer == null)
			{
				return null;
			}
			Matrix4x4[] array = new Matrix4x4[1];
			instanceMatricesBuffer.GetData(array, 0, num, 1);
			array[0].SetRow(3, new Vector4(0f, 0f, 0f, 1f));
			return array[0];
		}

		public Matrix4x4[] GetInstanceMatricesImmediate(int startIndex, int count, bool clearBottomRow = true)
		{
			if (instanceMatricesBuffer == null || count <= 0 || startIndex < 0 || startIndex >= instanceCount)
			{
				return Array.Empty<Matrix4x4>();
			}
			int num = Mathf.Min(count, instanceCount - startIndex);
			Matrix4x4[] array = new Matrix4x4[num];
			instanceMatricesBuffer.GetData(array, 0, startIndex, num);
			if (clearBottomRow)
			{
				for (int i = 0; i < array.Length; i++)
				{
					array[i].SetRow(3, new Vector4(0f, 0f, 0f, 1f));
				}
			}
			return array;
		}

		public void GetInstanceMatrixAsync(Handle handle, Action<Matrix4x4?> callback)
		{
			ushort physical = ResolveHandle(handle);
			if (physical >= instanceCount || instanceMatricesBuffer == null)
			{
				callback?.Invoke(null);
				return;
			}
			AsyncGPUReadback.Request(instanceMatricesBuffer, 64, 64 * physical, (AsyncGPUReadbackRequest request) =>
			{
				if (request.hasError || World.isShuttingDown)
				{
					callback?.Invoke(null);
				}
				else if (ResolveHandle(handle) != physical)
				{
					callback?.Invoke(null);
				}
				else
				{
					Matrix4x4 value = request.GetData<Matrix4x4>()[0];
					value.SetRow(3, new Vector4(0f, 0f, 0f, 1f));
					callback?.Invoke(value);
				}
			});
		}

		public bool SetInstanceMatrix(Handle handle, Matrix4x4 matrix, bool movementEnabled, bool collisionEnabled, bool rigidPushEnabled)
		{
			ushort num = ResolveHandle(handle);
			if (num >= instanceCount || instanceMatricesBuffer == null)
			{
				return false;
			}
			uint num2 = 0u;
			if (movementEnabled)
			{
				num2 |= 2;
			}
			if (collisionEnabled)
			{
				num2 |= 4;
			}
			if (rigidPushEnabled)
			{
				num2 |= 8;
			}
			matrix.m30 = (((num2 & 2) != 0) ? 0f : 1f);
			matrix.m31 = (((num2 & 4) != 0) ? 0f : 1f);
			matrix.m32 = (((num2 & 8) != 0) ? 0f : 1f);
			matrix.m33 = (int)handle.stableIndex;
			instanceMatricesBuffer.SetData(new Matrix4x4[1] { matrix }, 0, num, 1);
			return true;
		}

		public bool SetInstanceMatrix(Handle handle, Matrix4x4 matrix)
		{
			ushort num = ResolveHandle(handle);
			if (num >= instanceCount || instanceMatricesBuffer == null || setInstanceFlagsShader == null || _setInstanceMatrixKernel < 0)
			{
				return false;
			}
			setInstanceFlagsShader.SetBuffer(_setInstanceMatrixKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			setInstanceFlagsShader.SetInt(Constants.setInstanceMatrixPhysicalIndexID, num);
			setInstanceFlagsShader.SetMatrix(Constants.setInstanceMatrixValueID, matrix);
			setInstanceFlagsShader.Dispatch(_setInstanceMatrixKernel, 1, 1, 1);
			return true;
		}

		public void SetInstanceFlag(Handle handle, InstanceFlags flag, bool enable)
		{
			if (ResolveHandle(handle) < instanceCount)
			{
				uint num = (uint)(1 << (int)flag);
				uint num2 = (enable ? num : 0u);
				if (_pendingFlagMap.TryGetValue(handle, out var value))
				{
					PendingFlagCommand value2 = _pendingFlagCmds[value];
					value2.dirty |= num;
					value2.values = (value2.values & ~num) | num2;
					_pendingFlagCmds[value] = value2;
				}
				else
				{
					_pendingFlagMap[handle] = _pendingFlagCmds.Count;
					_pendingFlagCmds.Add(new PendingFlagCommand
					{
						handle = handle,
						dirty = num,
						values = num2
					});
				}
			}
		}

		private void OnDestroy()
		{
			if (ActiveInstance == this)
			{
				ActiveInstance = null;
			}
			instanceMatricesBuffer?.Release();
			velocityBuffer?.Release();
			gridCellCounts?.Release();
			gridParticleIndices?.Release();
			_manualRepulsionInsertionsBuffer?.Release();
			instanceInfoBuffer?.Release();
			lastTimeOnGroundBuffer?.Release();
			_flagCmdsBuffer?.Release();
			_indexOffsetsBuffer?.Release();
			for (int i = 0; i < templates.Count; i++)
			{
				templates[i].ReleaseLODBuffers();
				templates[i].ReleaseRuntimeMaterials();
			}
		}

		public void ClearInstances()
		{
			HashSet<Handle> hashSet = new HashSet<Handle>();
			int num = instanceCount;
			for (int i = 0; i < num; i++)
			{
				Handle item = _physicalToHandle[i];
				if (!item.isNull && !_pendingDeletes.Contains(item))
				{
					hashSet.Add(item);
				}
			}
			foreach (PendingInsert pendingInsert in _pendingInserts)
			{
				if (pendingInsert.handles == null)
				{
					continue;
				}
				for (int j = 0; j < pendingInsert.handles.Length; j++)
				{
					if (!pendingInsert.handles[j].isNull)
					{
						hashSet.Add(pendingInsert.handles[j]);
					}
				}
			}
			_pendingInserts.Clear();
			_pendingDeletes.Clear();
			_pendingDeleteReasons.Clear();
			_pendingFlagCmds.Clear();
			_pendingFlagMap.Clear();
			Array.Fill(_handleToPhysical, ushort.MaxValue);
			_instanceCount = 0;
			for (int k = 0; k < templates.Count; k++)
			{
				templates[k].startIndex = 0;
				templates[k].count = 0;
			}
			UpdateLargeObjectPhysicalIndex();
			Array.Clear(_physicalToHandle, 0, _physicalToHandle.Length);
			World.gatAnimationManager?.SetInstanceCount(0);
			NotifyInstanceHandlesChanged();
			NotifyGATCountChanged();
			foreach (Handle item2 in hashSet)
			{
				onHandleDeleted?.Invoke(item2, DeletionReason.NONE);
			}
		}

		public Handle[] GetAllHandlesByTemplate(int templateIndex)
		{
			if (templateIndex < 0 || templateIndex >= templates.Count)
			{
				return Array.Empty<Handle>();
			}
			GATTemplateEntry gATTemplateEntry = templates[templateIndex];
			if (gATTemplateEntry.count <= 0)
			{
				return Array.Empty<Handle>();
			}
			Handle[] array = new Handle[gATTemplateEntry.count];
			Array.Copy(_physicalToHandle, gATTemplateEntry.startIndex, array, 0, gATTemplateEntry.count);
			return array;
		}
	}
}
