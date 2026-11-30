using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace GAT
{
	public class BuildPartManager : MonoBehaviour, IWorldSerializationParticipant
	{
		private readonly struct PartKey : IEquatable<PartKey>
		{
			private readonly ulong value;

			public uint packedPos => (uint)value;

			public uint packedTemplateRotation => (uint)(value >> 32);

			public int TemplateIndex => (int)(packedTemplateRotation & 0xFFFF);

			public BuildPart.Rotation Rotation => (BuildPart.Rotation)(packedTemplateRotation >> 16);

			public Vector3Int Position => Cell.Unpack(packedPos);

			public PartKey(int templateIndex, Vector3Int pos, BuildPart.Rotation rot)
				: this(templateIndex, Cell.Pack(pos), rot)
			{
			}

			public PartKey(int templateIndex, uint packedPos, BuildPart.Rotation rot)
			{
				if ((uint)templateIndex > 65535u)
				{
					throw new ArgumentOutOfRangeException("templateIndex");
				}
				if ((uint)rot > 65535u)
				{
					throw new ArgumentOutOfRangeException("rot");
				}
				uint num = (uint)((ushort)templateIndex | ((ushort)rot << 16));
				value = packedPos | ((ulong)num << 32);
			}

			public PartKey(ulong value)
			{
				this.value = value;
			}

			public bool Equals(PartKey other)
			{
				return value == other.value;
			}

			public override bool Equals(object obj)
			{
				if (obj is PartKey other)
				{
					return Equals(other);
				}
				return false;
			}

			public override int GetHashCode()
			{
				return value.GetHashCode();
			}
		}

		public readonly struct BuildPartTransitionToken : IEquatable<BuildPartTransitionToken>
		{
			private readonly int id;

			internal BuildPartTransitionToken(int id)
			{
				this.id = id;
			}

			public bool Equals(BuildPartTransitionToken other)
			{
				return id == other.id;
			}

			public override bool Equals(object obj)
			{
				if (obj is BuildPartTransitionToken other)
				{
					return Equals(other);
				}
				return false;
			}

			public override int GetHashCode()
			{
				return id;
			}
		}

		private struct CollisionIds
		{
			public int blockId;

			public int cpuCollisionId;
		}

		private struct BuildPartRuntimeInfo
		{
			public PartKey key;

			public ushort renderOffset;

			public byte renderCount;

			public ushort collisionOffset;

			public byte collisionCount;

			private byte flags;

			public bool active => (flags & 1) != 0;

			public bool transient => (flags & 2) != 0;

			public BuildPartRuntimeInfo(PartKey key, ushort renderOffset, byte renderCount, ushort collisionOffset, byte collisionCount, bool transient)
			{
				this.key = key;
				this.renderOffset = renderOffset;
				this.renderCount = renderCount;
				this.collisionOffset = collisionOffset;
				this.collisionCount = collisionCount;
				flags = (byte)(1 | (transient ? 2 : 0));
			}
		}

		private struct SpecialPartData
		{
			public LogicData logicCustomData;

			public GATStation station;
		}

		private struct PoolRange
		{
			public int offset;

			public int count;
		}

		private readonly struct BuildPartTransitionRuntime
		{
			public readonly PartKey sourceKey;

			public readonly PartKey intermediateKey;

			public readonly PartKey finalKey;

			public BuildPartTransitionRuntime(PartKey sourceKey, PartKey intermediateKey, PartKey finalKey)
			{
				this.sourceKey = sourceKey;
				this.intermediateKey = intermediateKey;
				this.finalKey = finalKey;
			}
		}

		[SerializeField]
		private List<BuildPart> buildPartTemplates;

		[SerializeField]
		private LogicManagerBase[] logicManagers;

		private const string WorldSerializationSectionId = "build.parts";

		private const string StationSerializationSectionId = "build.stations";

		private const byte RuntimeActiveFlag = 1;

		private const byte RuntimeTransientFlag = 2;

		private readonly List<BuildPartRuntimeInfo> m_runtime = new List<BuildPartRuntimeInfo>();

		private readonly Stack<int> m_freeRuntimeIds = new Stack<int>();

		private readonly Dictionary<PartKey, int> m_runtimeIdByKey = new Dictionary<PartKey, int>();

		private readonly Dictionary<int, int> m_runtimeIdByBlockId = new Dictionary<int, int>();

		private readonly Dictionary<int, int> m_runtimeIdByCpuCollisionId = new Dictionary<int, int>();

		private readonly List<int> m_renderIdPool = new List<int>();

		private readonly List<CollisionIds> m_collisionIdPool = new List<CollisionIds>();

		private readonly List<PoolRange> m_freeRenderRanges = new List<PoolRange>();

		private readonly List<PoolRange> m_freeCollisionRanges = new List<PoolRange>();

		private readonly Dictionary<int, SpecialPartData> m_specialDataByRuntimeId = new Dictionary<int, SpecialPartData>();

		private readonly Dictionary<BuildPartTransitionToken, BuildPartTransitionRuntime> m_buildPartTransitions = new Dictionary<BuildPartTransitionToken, BuildPartTransitionRuntime>();

		private readonly Dictionary<ulong, BuildPartTransitionToken> m_transitionIdByPlacement = new Dictionary<ulong, BuildPartTransitionToken>();

		private int m_activeRuntimeCount;

		private int m_nextTransitionId = 1;

		public IReadOnlyList<BuildPart> BuildPartTemplates => buildPartTemplates;

		public event Action onTransientBuildPartTransitionsCleared;

		public event Action<BuildPart, Vector3Int, BuildPart.Rotation> onBuildPartRemoved;

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("build.parts", this, 80, SaveWorldSerialization, LoadWorldSerialization);
				serializer.Register("build.stations", this, 120, SaveStationSerialization, LoadStationSerialization);
			}
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			SaveTo(stream);
			yield break;
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			if (!LoadFrom(stream))
			{
				throw new InvalidDataException("Build-part section could not be loaded.");
			}
			yield break;
		}

		private IEnumerator SaveStationSerialization(MemoryStream stream)
		{
			using (BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.WriteSerializationMagic(binaryWriter, 66, 83, 84);
				int num = 0;
				for (int i = 0; i < m_runtime.Count; i++)
				{
					BuildPartRuntimeInfo buildPartRuntimeInfo = m_runtime[i];
					if (buildPartRuntimeInfo.active && !buildPartRuntimeInfo.transient && m_specialDataByRuntimeId.TryGetValue(i, out var value) && value.station != null)
					{
						num++;
					}
				}
				binaryWriter.Write(num);
				List<GATStation.SlotAssignment> list = new List<GATStation.SlotAssignment>();
				for (int j = 0; j < m_runtime.Count; j++)
				{
					BuildPartRuntimeInfo buildPartRuntimeInfo2 = m_runtime[j];
					if (buildPartRuntimeInfo2.active && !buildPartRuntimeInfo2.transient && m_specialDataByRuntimeId.TryGetValue(j, out var value2) && value2.station != null)
					{
						binaryWriter.Write(buildPartRuntimeInfo2.key.packedPos);
						binaryWriter.Write(buildPartRuntimeInfo2.key.packedTemplateRotation);
						value2.station.GetSlotAssignments(list);
						binaryWriter.Write(list.Count);
						for (int k = 0; k < list.Count; k++)
						{
							GATStation.SlotAssignment slotAssignment = list[k];
							binaryWriter.Write(slotAssignment.handle.stableIndex);
							binaryWriter.Write(slotAssignment.slotIndex);
						}
					}
				}
			}
			yield break;
		}

		private IEnumerator LoadStationSerialization(MemoryStream stream)
		{
			using (BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.ReadSerializationMagic(binaryReader, stream, 66, 83, 84, "station section");
				int num = binaryReader.ReadInt32();
				if (num < 0)
				{
					throw new InvalidDataException("Invalid station count.");
				}
				for (int i = 0; i < num; i++)
				{
					uint num2 = binaryReader.ReadUInt32();
					uint num3 = binaryReader.ReadUInt32();
					PartKey key = new PartKey(num2 | ((ulong)num3 << 32));
					bool num4 = m_runtimeIdByKey.TryGetValue(key, out var value);
					int num5 = binaryReader.ReadInt32();
					if (num5 < 0 || num5 > (stream.Length - stream.Position) / 6)
					{
						throw new InvalidDataException("Invalid station assignment count.");
					}
					if (!num4 || !TryGetRuntime(value, out var runtime) || runtime.transient || !m_specialDataByRuntimeId.TryGetValue(value, out var value2) || value2.station == null)
					{
						for (int j = 0; j < num5; j++)
						{
							binaryReader.ReadUInt16();
							binaryReader.ReadInt32();
						}
						continue;
					}
					value2.station.ClearAssignmentsForRestore();
					for (int k = 0; k < num5; k++)
					{
						Handle handle = new Handle
						{
							stableIndex = binaryReader.ReadUInt16()
						};
						int slotIndex = binaryReader.ReadInt32();
						value2.station.RestoreAssignment(handle, slotIndex);
					}
				}
				if (stream.Position != stream.Length)
				{
					throw new InvalidDataException("Station section contains trailing data.");
				}
			}
			yield break;
		}

		private Vector3Int RotateNavPosition(Vector3Int v, BuildPart template, BuildPart.Rotation rot)
		{
			if (template.placementStyle == PlacementStyle.ODD)
			{
				Vector3 placementPivot = template.GetPlacementPivot();
				Vector3 vector = new Vector3((float)v.x + 0.5f, v.y, (float)v.z + 0.5f);
				Quaternion quaternion = Quaternion.Euler(0f, 90f * (float)rot, 0f);
				Vector3 vector2 = placementPivot + quaternion * (vector - placementPivot);
				return new Vector3Int(Mathf.RoundToInt(vector2.x - 0.5f), v.y, Mathf.RoundToInt(vector2.z - 0.5f));
			}
			return rot switch
			{
				BuildPart.Rotation.R_0 => v, 
				BuildPart.Rotation.R_90 => new Vector3Int(v.z, v.y, -v.x - 1), 
				BuildPart.Rotation.R_180 => new Vector3Int(-v.x - 1, v.y, -v.z - 1), 
				BuildPart.Rotation.R_270 => new Vector3Int(-v.z - 1, v.y, v.x), 
				_ => v, 
			};
		}

		public int GetTemplateIndex(BuildPart part)
		{
			if (buildPartTemplates == null || part == null)
			{
				return -1;
			}
			return buildPartTemplates.IndexOf(part);
		}

		public bool TryGetInteractivityData(int blockId, out LogicData data)
		{
			data = null;
			if (m_runtimeIdByBlockId.TryGetValue(blockId, out var value) && TryGetRuntime(value, out var runtime) && !runtime.transient && m_specialDataByRuntimeId.TryGetValue(value, out var value2))
			{
				return (data = value2.logicCustomData) != null;
			}
			return false;
		}

		public bool ShouldShowInteractCrosshair(LogicData data)
		{
			if (!TryGetBuildPart(data, out var buildPart, out var _, out var _))
			{
				return false;
			}
			int logicManager;
			if ((logicManager = (int)buildPart.logicManager) != 0 && logicManagers != null && logicManager >= 0 && logicManager < logicManagers.Length && logicManagers[logicManager] != null)
			{
				return logicManagers[logicManager].ShowInteractCrosshair;
			}
			return false;
		}

		public bool TryGetCpuInteractivityData(int boxId, out LogicData data)
		{
			data = null;
			if (m_runtimeIdByCpuCollisionId.TryGetValue(boxId, out var value) && TryGetRuntime(value, out var runtime) && !runtime.transient && m_specialDataByRuntimeId.TryGetValue(value, out var value2))
			{
				return (data = value2.logicCustomData) != null;
			}
			return false;
		}

		public bool TryGetBuildPart(LogicData data, out BuildPart buildPart, out Vector3Int gridPos, out BuildPart.Rotation rotation)
		{
			buildPart = null;
			gridPos = default;
			rotation = BuildPart.Rotation.R_0;
			if (data == null || !TryGetRuntime(data.parentId, out var runtime) || runtime.transient || !m_specialDataByRuntimeId.TryGetValue(data.parentId, out var value) || value.logicCustomData != data || buildPartTemplates == null || runtime.key.TemplateIndex < 0 || runtime.key.TemplateIndex >= buildPartTemplates.Count)
			{
				return false;
			}
			buildPart = buildPartTemplates[runtime.key.TemplateIndex];
			gridPos = runtime.key.Position;
			rotation = runtime.key.Rotation;
			return buildPart != null;
		}

		public bool TryGetBuildPart(Vector3Int gridPos, BuildPart.Rotation rotation, out BuildPart buildPart)
		{
			buildPart = null;
			if (buildPartTemplates == null)
			{
				return false;
			}
			for (int i = 0; i < m_runtime.Count; i++)
			{
				BuildPartRuntimeInfo buildPartRuntimeInfo = m_runtime[i];
				if (buildPartRuntimeInfo.active && !buildPartRuntimeInfo.transient && !(buildPartRuntimeInfo.key.Position != gridPos) && buildPartRuntimeInfo.key.Rotation == rotation && buildPartRuntimeInfo.key.TemplateIndex >= 0 && buildPartRuntimeInfo.key.TemplateIndex < buildPartTemplates.Count)
				{
					buildPart = buildPartTemplates[buildPartRuntimeInfo.key.TemplateIndex];
					return buildPart != null;
				}
			}
			return false;
		}

		public bool TryBeginBuildPartTransition(LogicData data, BuildPart intermediate, BuildPart finalState, out BuildPartTransitionToken token)
		{
			token = default;
			if (!TryGetBuildPart(data, out var buildPart, out var gridPos, out var rotation) || intermediate == null || finalState == null)
			{
				return false;
			}
			int templateIndex = GetTemplateIndex(buildPart);
			int templateIndex2 = GetTemplateIndex(intermediate);
			int templateIndex3 = GetTemplateIndex(finalState);
			if (templateIndex < 0 || templateIndex2 < 0 || templateIndex3 < 0 || templateIndex == templateIndex2 || templateIndex == templateIndex3 || templateIndex2 == templateIndex3)
			{
				return false;
			}
			ulong key = Cell.Pack(gridPos) | ((ulong)(uint)rotation << 32);
			if (m_transitionIdByPlacement.ContainsKey(key))
			{
				return false;
			}
			PartKey sourceKey = new PartKey(templateIndex, gridPos, rotation);
			PartKey partKey = new PartKey(templateIndex2, gridPos, rotation);
			PartKey partKey2 = new PartKey(templateIndex3, gridPos, rotation);
			if (m_runtimeIdByKey.ContainsKey(partKey) || m_runtimeIdByKey.ContainsKey(partKey2))
			{
				return false;
			}
			RemoveBuildPart(templateIndex, gridPos, rotation);
			if (!TryCreateBuildPart(templateIndex2, gridPos, rotation, transient: true))
			{
				TryCreateBuildPart(templateIndex, gridPos, rotation, transient: false);
				return false;
			}
			token = new BuildPartTransitionToken(m_nextTransitionId++);
			BuildPartTransitionRuntime value = new BuildPartTransitionRuntime(sourceKey, partKey, partKey2);
			m_buildPartTransitions.Add(token, value);
			m_transitionIdByPlacement.Add(key, token);
			return true;
		}

		public bool TryCompleteBuildPartTransition(BuildPartTransitionToken token)
		{
			if (!m_buildPartTransitions.TryGetValue(token, out var value))
			{
				return false;
			}
			if (!m_runtimeIdByKey.TryGetValue(value.intermediateKey, out var value2) || !TryGetRuntime(value2, out var runtime) || !runtime.transient)
			{
				RemoveBuildPartTransitionRecord(token, value);
				return false;
			}
			if (m_runtimeIdByKey.ContainsKey(value.finalKey))
			{
				RemoveBuildPart(value.intermediateKey.TemplateIndex, value.intermediateKey.Position, value.intermediateKey.Rotation);
				TryCreateBuildPart(value.sourceKey.TemplateIndex, value.sourceKey.Position, value.sourceKey.Rotation, transient: false);
				RemoveBuildPartTransitionRecord(token, value);
				return false;
			}
			RemoveBuildPart(value.intermediateKey.TemplateIndex, value.intermediateKey.Position, value.intermediateKey.Rotation);
			if (!TryCreateBuildPart(value.finalKey.TemplateIndex, value.finalKey.Position, value.finalKey.Rotation, transient: false))
			{
				TryCreateBuildPart(value.sourceKey.TemplateIndex, value.sourceKey.Position, value.sourceKey.Rotation, transient: false);
				RemoveBuildPartTransitionRecord(token, value);
				return false;
			}
			RemoveBuildPartTransitionRecord(token, value);
			return true;
		}

		public bool TryReplaceBuildPart(LogicData data, BuildPart replacement)
		{
			if (!TryGetBuildPart(data, out var buildPart, out var gridPos, out var rotation) || replacement == null)
			{
				return false;
			}
			return TryReplaceBuildPart(buildPart, gridPos, rotation, replacement);
		}

		public bool TryReplaceBuildPart(BuildPart current, Vector3Int gridPos, BuildPart.Rotation rotation, BuildPart replacement)
		{
			if (current == null || replacement == null)
			{
				return false;
			}
			int templateIndex = GetTemplateIndex(current);
			int templateIndex2 = GetTemplateIndex(replacement);
			if (templateIndex < 0 || templateIndex2 < 0 || templateIndex == templateIndex2)
			{
				return false;
			}
			PartKey key = new PartKey(templateIndex, gridPos, rotation);
			if (!m_runtimeIdByKey.ContainsKey(key))
			{
				return false;
			}
			PartKey key2 = new PartKey(templateIndex2, gridPos, rotation);
			if (m_runtimeIdByKey.ContainsKey(key2))
			{
				return false;
			}
			RemoveBuildPart(templateIndex, gridPos, rotation);
			if (!TryCreateBuildPart(templateIndex2, gridPos, rotation, transient: false))
			{
				TryCreateBuildPart(templateIndex, gridPos, rotation, transient: false);
				return false;
			}
			return true;
		}

		public void Interact(LogicData data)
		{
			int logicManager;
			if (data != null && TryGetRuntime(data.parentId, out var runtime) && !runtime.transient && m_specialDataByRuntimeId.TryGetValue(data.parentId, out var value) && value.logicCustomData == data && buildPartTemplates != null && runtime.key.TemplateIndex < buildPartTemplates.Count && (logicManager = (int)buildPartTemplates[runtime.key.TemplateIndex].logicManager) != 0 && logicManagers != null && logicManager >= 0 && logicManager < logicManagers.Length)
			{
				logicManagers[logicManager]?.OnPrimary(data);
			}
		}

		public bool TryGetBuildPart(World.HitInfo hit, out int templateIndex, out Vector3Int gridPos, out BuildPart.Rotation rotation)
		{
			templateIndex = -1;
			gridPos = default;
			rotation = BuildPart.Rotation.R_0;
			if ((hit.boxId.HasValue && m_runtimeIdByCpuCollisionId.TryGetValue(hit.boxId.Value, out var value)) || (hit.blockId.HasValue && m_runtimeIdByBlockId.TryGetValue(hit.blockId.Value, out value)))
			{
				if (!TryGetRuntime(value, out var runtime))
				{
					return false;
				}
				if (runtime.transient)
				{
					return false;
				}
				templateIndex = runtime.key.TemplateIndex;
				gridPos = runtime.key.Position;
				rotation = runtime.key.Rotation;
				return true;
			}
			return false;
		}

		public void CreateBuildPart(int buildPartTemplateIndex, Vector3Int gridPos, BuildPart.Rotation rotation)
		{
			TryCreateBuildPart(buildPartTemplateIndex, gridPos, rotation, transient: false);
		}

		private bool TryCreateBuildPart(int buildPartTemplateIndex, Vector3Int gridPos, BuildPart.Rotation rotation, bool transient)
		{
			if (!Cell.IsCellCoordInBounds(gridPos))
			{
				Debug.LogError($"[BuildPartManager] Build part position {gridPos} is outside Cell bounds.");
				return false;
			}
			if (buildPartTemplates == null || buildPartTemplateIndex < 0 || buildPartTemplateIndex >= buildPartTemplates.Count || buildPartTemplates[buildPartTemplateIndex] == null)
			{
				return false;
			}
			PartKey key = new PartKey(buildPartTemplateIndex, gridPos, rotation);
			if (m_runtimeIdByKey.ContainsKey(key))
			{
				return false;
			}
			BuildPart buildPart = buildPartTemplates[buildPartTemplateIndex];
			int num = 0;
			for (int i = 0; i < buildPart.MeshMaterialCount; i++)
			{
				if (buildPart.GetMesh(i) != null)
				{
					num++;
				}
			}
			int num2 = ((buildPart.collisionShapes != null) ? buildPart.collisionShapes.Count : 0);
			if (num > 255 || num2 > 255)
			{
				Debug.LogError("[BuildPartManager] Build part '" + buildPart.name + "' exceeds the maximum of 255 render or collision objects.");
				return false;
			}
			if (!TryAllocateRange(m_renderIdPool, m_freeRenderRanges, num, out var offset))
			{
				Debug.LogError("[BuildPartManager] Render ID pool is exhausted while creating '" + buildPart.name + "'.");
				return false;
			}
			if (!TryAllocateRange(m_collisionIdPool, m_freeCollisionRanges, num2, out var offset2))
			{
				ReleaseRange(m_freeRenderRanges, offset, (byte)num);
				Debug.LogError("[BuildPartManager] Collision ID pool is exhausted while creating '" + buildPart.name + "'.");
				return false;
			}
			for (int j = 0; j < num; j++)
			{
				m_renderIdPool[offset + j] = -1;
			}
			for (int k = 0; k < num2; k++)
			{
				m_collisionIdPool[offset2 + k] = new CollisionIds
				{
					blockId = -1,
					cpuCollisionId = -1
				};
			}
			Matrix4x4 placementMatrix = buildPart.GetPlacementMatrix(gridPos, rotation);
			Quaternion rotation2 = placementMatrix.rotation;
			BuildPartRuntimeInfo runtime = new BuildPartRuntimeInfo(key, offset, (byte)num, offset2, (byte)num2, transient);
			int num3 = AddRuntime(runtime);
			m_runtimeIdByKey.Add(key, num3);
			LogicData logicData = null;
			GATStation gATStation = null;
			if (buildPart.logicManager != LogicManagerEnum.NONE)
			{
				logicData = new LogicData
				{
					data = null,
					parentId = num3
				};
			}
			if (buildPart.mask == CPUCollisionType.BUILD_PLAN)
			{
				Debug.LogError("[BuildPartManager] Build part '" + buildPart.name + "' uses BUILD_PLAN, which is reserved for previews.");
			}
			else if (buildPart.mask == CPUCollisionType.GAT_STATION)
			{
				if (buildPart.stationTemplate == null)
				{
					Debug.LogError("[BuildPartManager] Build part '" + buildPart.name + "' uses GAT_STATION without a GATStationTemplate.");
				}
				else
				{
					gATStation = new GATStation(placementMatrix.GetPosition(), rotation2, buildPart.stationTemplate);
				}
			}
			if (logicData != null || gATStation != null)
			{
				m_specialDataByRuntimeId.Add(num3, new SpecialPartData
				{
					logicCustomData = logicData,
					station = gATStation
				});
			}
			int num4 = 0;
			bool flag = buildPart.rigidTransformPrefab == null || (World.staticRenderer?.SupportsRigidTransformPreviews ?? false);
			int num5 = 0;
			while (flag && num5 < buildPart.MeshMaterialCount)
			{
				if (!(buildPart.GetMesh(num5) == null))
				{
					int value = World.staticRenderer.AddMesh(buildPartTemplateIndex, num5, placementMatrix);
					m_renderIdPool[offset + num4] = value;
					num4++;
				}
				num5++;
			}
			for (int l = 0; l < num2; l++)
			{
				Matrix4x4 matrix4x = buildPart.collisionShapes[l];
				Matrix4x4 matrix4x2 = placementMatrix * matrix4x;
				int num6 = World.blockManager.AddBlock(matrix4x2.GetPosition(), matrix4x2.rotation, matrix4x2.lossyScale);
				CollisionIds value2 = new CollisionIds
				{
					blockId = num6,
					cpuCollisionId = -1
				};
				if (num6 >= 0)
				{
					m_runtimeIdByBlockId[num6] = num3;
				}
				if (buildPart.mask != CPUCollisionType.BUILD_PLAN && (buildPart.mask != CPUCollisionType.GAT_STATION || gATStation != null) && World.box3DManager != null)
				{
					int num7 = World.box3DManager.CreateStaticBox(matrix4x2.GetPosition(), matrix4x2.rotation, matrix4x2.lossyScale, buildPart.mask, gATStation, buildPart.platformAttributes);
					if (num7 >= 0)
					{
						value2.cpuCollisionId = num7;
						m_runtimeIdByCpuCollisionId[num7] = num3;
					}
				}
				m_collisionIdPool[offset2 + l] = value2;
			}
			foreach (BuildPart.NavEdge navPrevent in buildPart.navPrevents)
			{
				Vector3Int vector3Int = RotateNavPosition(navPrevent.cell, buildPart, rotation);
				Side side = BuildPart.RotateNeighborSide(navPrevent.side, rotation);
				BuildPart.NavEdge edge = new BuildPart.NavEdge(gridPos + vector3Int, side);
				edge.Absolute();
				World.navManager.AddPrevent(edge);
			}
			return true;
		}

		public void RemoveBuildPart(int buildPartTemplateIndex, Vector3Int gridPos, BuildPart.Rotation rotation)
		{
			PartKey key = new PartKey(buildPartTemplateIndex, gridPos, rotation);
			if (!m_runtimeIdByKey.TryGetValue(key, out var value) || !TryGetRuntime(value, out var runtime))
			{
				return;
			}
			for (int i = 0; i < runtime.renderCount; i++)
			{
				int index = runtime.renderOffset + i;
				int num = m_renderIdPool[index];
				if (num >= 0)
				{
					World.staticRenderer.RemoveMesh(num);
				}
				m_renderIdPool[index] = -1;
			}
			ReleaseRange(m_freeRenderRanges, runtime.renderOffset, runtime.renderCount);
			for (int j = 0; j < runtime.collisionCount; j++)
			{
				int index2 = runtime.collisionOffset + j;
				CollisionIds collisionIds = m_collisionIdPool[index2];
				if (collisionIds.cpuCollisionId >= 0)
				{
					World.box3DManager?.RemoveBox(collisionIds.cpuCollisionId);
					m_runtimeIdByCpuCollisionId.Remove(collisionIds.cpuCollisionId);
				}
				if (collisionIds.blockId >= 0)
				{
					World.blockManager.RemoveBlock(collisionIds.blockId);
					m_runtimeIdByBlockId.Remove(collisionIds.blockId);
				}
				m_collisionIdPool[index2] = new CollisionIds
				{
					blockId = -1,
					cpuCollisionId = -1
				};
			}
			ReleaseRange(m_freeCollisionRanges, runtime.collisionOffset, runtime.collisionCount);
			if (m_specialDataByRuntimeId.TryGetValue(value, out var value2))
			{
				value2.station?.Dispose();
				m_specialDataByRuntimeId.Remove(value);
			}
			BuildPart buildPart = buildPartTemplates[runtime.key.TemplateIndex];
			foreach (BuildPart.NavEdge navPrevent in buildPart.navPrevents)
			{
				Vector3Int position = runtime.key.Position;
				Vector3Int vector3Int = RotateNavPosition(navPrevent.cell, buildPart, runtime.key.Rotation);
				Side side = BuildPart.RotateNeighborSide(navPrevent.side, runtime.key.Rotation);
				BuildPart.NavEdge edge = new BuildPart.NavEdge(position + vector3Int, side);
				edge.Absolute();
				World.navManager.RemovePrevent(edge);
			}
			m_runtimeIdByKey.Remove(key);
			RemoveRuntime(value);
			onBuildPartRemoved?.Invoke(buildPart, runtime.key.Position, runtime.key.Rotation);
		}

		private void RemoveBuildPartTransitionRecord(BuildPartTransitionToken token, BuildPartTransitionRuntime transition)
		{
			m_buildPartTransitions.Remove(token);
			m_transitionIdByPlacement.Remove(transition.sourceKey.packedPos | ((ulong)(uint)transition.sourceKey.Rotation << 32));
		}

		private void ClearTransientBuildPartTransitions()
		{
			if (m_buildPartTransitions.Count > 0)
			{
				List<BuildPartTransitionRuntime> list = new List<BuildPartTransitionRuntime>(m_buildPartTransitions.Values);
				for (int i = 0; i < list.Count; i++)
				{
					BuildPartTransitionRuntime buildPartTransitionRuntime = list[i];
					if (m_runtimeIdByKey.ContainsKey(buildPartTransitionRuntime.intermediateKey))
					{
						RemoveBuildPart(buildPartTransitionRuntime.intermediateKey.TemplateIndex, buildPartTransitionRuntime.intermediateKey.Position, buildPartTransitionRuntime.intermediateKey.Rotation);
					}
				}
			}
			m_buildPartTransitions.Clear();
			m_transitionIdByPlacement.Clear();
			onTransientBuildPartTransitionsCleared?.Invoke();
		}

		public void SaveTo(MemoryStream stream)
		{
			if (stream == null || !stream.CanWrite)
			{
				throw new ArgumentException("A writable stream is required.", "stream");
			}
			using BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
			binaryWriter.Write((byte)66);
			binaryWriter.Write((byte)80);
			binaryWriter.Write((byte)77);
			binaryWriter.Write(GetSerializedBuildPartCount());
			for (int i = 0; i < m_runtime.Count; i++)
			{
				BuildPartRuntimeInfo buildPartRuntimeInfo = m_runtime[i];
				if (buildPartRuntimeInfo.active && !buildPartRuntimeInfo.transient)
				{
					binaryWriter.Write((byte)((uint)(buildPartRuntimeInfo.key.TemplateIndex << 2) | (uint)buildPartRuntimeInfo.key.Rotation));
					Vector3Int position = buildPartRuntimeInfo.key.Position;
					binaryWriter.Write((short)position.x);
					binaryWriter.Write((short)position.y);
					binaryWriter.Write((short)position.z);
				}
			}
			foreach (BuildPartTransitionRuntime value in m_buildPartTransitions.Values)
			{
				binaryWriter.Write((byte)((uint)(value.finalKey.TemplateIndex << 2) | (uint)value.finalKey.Rotation));
				Vector3Int position2 = value.finalKey.Position;
				binaryWriter.Write((short)position2.x);
				binaryWriter.Write((short)position2.y);
				binaryWriter.Write((short)position2.z);
			}
			binaryWriter.Flush();
		}

		private int GetSerializedBuildPartCount()
		{
			int num = m_buildPartTransitions.Count;
			for (int i = 0; i < m_runtime.Count; i++)
			{
				if (m_runtime[i].active && !m_runtime[i].transient)
				{
					num++;
				}
			}
			return num;
		}

		public void Save(string mapName)
		{
			using MemoryStream memoryStream = new MemoryStream();
			SaveTo(memoryStream);
			string contents = Convert.ToBase64String(memoryStream.ToArray());
			string text = Path.Combine(Application.persistentDataPath, mapName + ".bpm");
			File.WriteAllText(text, contents);
			Debug.Log($"[BuildPartManager] Saved {GetSerializedBuildPartCount()} parts to {text}");
		}

		public bool LoadFrom(MemoryStream stream)
		{
			if (stream == null || !stream.CanRead)
			{
				throw new ArgumentException("A readable stream is required.", "stream");
			}
			long position = stream.Position;
			if (stream.Length - position < 7)
			{
				Debug.LogError("[BuildPartManager] Invalid .bpm stream.");
				return false;
			}
			using BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
			if (binaryReader.ReadByte() != 66 || binaryReader.ReadByte() != 80 || binaryReader.ReadByte() != 77)
			{
				Debug.LogError("[BuildPartManager] Invalid .bpm stream.");
				return false;
			}
			int num = binaryReader.ReadInt32();
			long num2 = stream.Length - stream.Position;
			if (num < 0 || num > num2 / 7)
			{
				Debug.LogError("[BuildPartManager] Invalid .bpm part count.");
				return false;
			}
			List<PartKey> list = new List<PartKey>(num);
			for (int i = 0; i < num; i++)
			{
				byte num3 = binaryReader.ReadByte();
				int num4 = num3 >> 2;
				BuildPart.Rotation rot = (BuildPart.Rotation)(num3 & 3);
				short x = binaryReader.ReadInt16();
				short y = binaryReader.ReadInt16();
				short z = binaryReader.ReadInt16();
				Vector3Int vector3Int = new Vector3Int(x, y, z);
				if (buildPartTemplates == null || num4 >= buildPartTemplates.Count)
				{
					Debug.LogWarning($"[BuildPartManager] Template index {num4} out of range; skipping part.");
				}
				else if (!Cell.IsCellCoordInBounds(vector3Int))
				{
					Debug.LogWarning($"[BuildPartManager] Part position {vector3Int} is outside Cell bounds; skipping part.");
				}
				else
				{
					list.Add(new PartKey(num4, vector3Int, rot));
				}
			}
			ClearTransientBuildPartTransitions();
			List<PartKey> list2 = new List<PartKey>(m_activeRuntimeCount);
			for (int j = 0; j < m_runtime.Count; j++)
			{
				BuildPartRuntimeInfo buildPartRuntimeInfo = m_runtime[j];
				if (buildPartRuntimeInfo.active)
				{
					list2.Add(buildPartRuntimeInfo.key);
				}
			}
			foreach (PartKey item in list2)
			{
				RemoveBuildPart(item.TemplateIndex, item.Position, item.Rotation);
			}
			for (int k = 0; k < list.Count; k++)
			{
				PartKey partKey = list[k];
				CreateBuildPart(partKey.TemplateIndex, partKey.Position, partKey.Rotation);
			}
			return true;
		}

		public void Load(string mapName)
		{
			string text = Path.Combine(Application.persistentDataPath, mapName + ".bpm");
			if (!File.Exists(text))
			{
				Debug.LogWarning("[BuildPartManager] Save file not found: " + text);
				return;
			}
			byte[] buffer;
			try
			{
				buffer = Convert.FromBase64String(File.ReadAllText(text));
			}
			catch (Exception ex)
			{
				Debug.LogError("[BuildPartManager] Failed to decode save file: " + ex.Message);
				return;
			}
			using MemoryStream stream = new MemoryStream(buffer);
			if (LoadFrom(stream))
			{
				Debug.Log("[BuildPartManager] Loaded build parts from " + text);
			}
		}

		private static bool TryAllocateRange<T>(List<T> pool, List<PoolRange> freeRanges, int count, out ushort offset)
		{
			offset = 0;
			if (count == 0)
			{
				return true;
			}
			for (int num = freeRanges.Count - 1; num >= 0; num--)
			{
				PoolRange value = freeRanges[num];
				if (value.count >= count)
				{
					if (value.offset > 65535)
					{
						return false;
					}
					offset = (ushort)value.offset;
					if (value.count == count)
					{
						freeRanges.RemoveAt(num);
					}
					else
					{
						value.offset += count;
						value.count -= count;
						freeRanges[num] = value;
					}
					return true;
				}
			}
			if (pool.Count > 65536 - count)
			{
				return false;
			}
			offset = (ushort)pool.Count;
			for (int i = 0; i < count; i++)
			{
				pool.Add(default);
			}
			return true;
		}

		private static void ReleaseRange(List<PoolRange> freeRanges, ushort offset, byte count)
		{
			if (count == 0)
			{
				return;
			}
			int num = offset;
			int num2 = num + count;
			int i;
			for (i = 0; i < freeRanges.Count && freeRanges[i].offset < num; i++)
			{
			}
			if (i > 0)
			{
				PoolRange poolRange = freeRanges[i - 1];
				int num3 = poolRange.offset + poolRange.count;
				if (num3 >= num)
				{
					num = poolRange.offset;
					num2 = Math.Max(num3, num2);
					freeRanges.RemoveAt(i - 1);
					i--;
				}
			}
			while (i < freeRanges.Count)
			{
				PoolRange poolRange2 = freeRanges[i];
				if (poolRange2.offset > num2)
				{
					break;
				}
				num2 = Math.Max(num2, poolRange2.offset + poolRange2.count);
				freeRanges.RemoveAt(i);
			}
			freeRanges.Insert(i, new PoolRange
			{
				offset = num,
				count = num2 - num
			});
		}

		private int AddRuntime(BuildPartRuntimeInfo runtime)
		{
			int num;
			if (m_freeRuntimeIds.Count > 0)
			{
				num = m_freeRuntimeIds.Pop();
				m_runtime[num] = runtime;
			}
			else
			{
				num = m_runtime.Count;
				m_runtime.Add(runtime);
			}
			m_activeRuntimeCount++;
			return num;
		}

		private void RemoveRuntime(int partId)
		{
			m_runtime[partId] = default;
			m_freeRuntimeIds.Push(partId);
			m_activeRuntimeCount--;
		}

		private bool TryGetRuntime(int partId, out BuildPartRuntimeInfo runtime)
		{
			runtime = default;
			if (partId < 0 || partId >= m_runtime.Count)
			{
				return false;
			}
			runtime = m_runtime[partId];
			return runtime.active;
		}
	}
}
