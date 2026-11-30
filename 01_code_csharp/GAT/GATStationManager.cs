using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class GATStationManager : MonoBehaviour
	{
		private struct StationEntry
		{
			public uint instanceIndex;

			public Vector3 position;

			public Quaternion rotation;
		}

		private readonly struct AssignmentInfo
		{
			public readonly GATStation station;

			public readonly Faction faction;

			public AssignmentInfo(GATStation station, Faction faction)
			{
				this.station = station;
				this.faction = faction;
			}
		}

		[SerializeField]
		private ComputeShader stationPlacementShader;

		private const int EntryStride = 32;

		private readonly List<GATStation> activeStations = new List<GATStation>();

		private readonly List<StationEntry> _entryList = new List<StationEntry>();

		private readonly Dictionary<Handle, AssignmentInfo> assignmentsByHandle = new Dictionary<Handle, AssignmentInfo>();

		private readonly int[] sleepingCountsByFaction = new int[8];

		private ComputeBuffer _entriesBuffer;

		private int _placeKernel = -1;

		private bool _needsReupload;

		public bool TryRegisterAssignment(GATStation station, Handle handle, Faction faction)
		{
			if (station == null || handle.isNull)
			{
				return false;
			}
			if (assignmentsByHandle.TryGetValue(handle, out var value))
			{
				return value.station == station;
			}
			assignmentsByHandle.Add(handle, new AssignmentInfo(station, faction));
			if (station.AssignedCount == 0)
			{
				activeStations.Add(station);
			}
			if (station.IsSleepStation)
			{
				sleepingCountsByFaction[(uint)faction]++;
			}
			_needsReupload = true;
			return true;
		}

		public void UnregisterAssignment(GATStation station, Handle handle)
		{
			if (station != null && assignmentsByHandle.TryGetValue(handle, out var value) && value.station == station)
			{
				assignmentsByHandle.Remove(handle);
				if (station.IsSleepStation)
				{
					int faction = (int)value.faction;
					sleepingCountsByFaction[faction]--;
				}
				if (station.AssignedCount == 0)
				{
					activeStations.Remove(station);
				}
				_needsReupload = true;
			}
		}

		public void OnInstanceHandlesChanged()
		{
			_needsReupload = true;
		}

		public bool IsHandleAssignedToStation(Handle handle)
		{
			if (!handle.isNull)
			{
				return assignmentsByHandle.ContainsKey(handle);
			}
			return false;
		}

		public bool TryGetAssignedStation(Handle handle, out GATStation station)
		{
			if (assignmentsByHandle.TryGetValue(handle, out var value))
			{
				station = value.station;
				return true;
			}
			station = null;
			return false;
		}

		public bool IsHandleAssignedToSleepingStation(Handle handle)
		{
			if (!handle.isNull && assignmentsByHandle.TryGetValue(handle, out var value))
			{
				return value.station.IsSleepStation;
			}
			return false;
		}

		public int GetSleepingInstanceCount(Faction faction)
		{
			return sleepingCountsByFaction[(uint)faction];
		}

		private void Awake()
		{
			if (stationPlacementShader != null)
			{
				_placeKernel = stationPlacementShader.FindKernel("PlaceInstances");
			}
		}

		private void OnEnable()
		{
			if (!(World.gat == null))
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
				World.gat.onGATInstanceLayoutChanged += OnInstanceHandlesChanged;
			}
		}

		private void OnDisable()
		{
			if (!(World.gat == null))
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
				World.gat.onGATInstanceLayoutChanged -= OnInstanceHandlesChanged;
			}
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			_needsReupload = true;
		}

		private void Update()
		{
			for (int i = 0; i < activeStations.Count; i++)
			{
				if (activeStations[i] != null && activeStations[i].Tick())
				{
					_needsReupload = true;
				}
			}
			if (!_needsReupload || stationPlacementShader == null || _placeKernel < 0 || World.gat == null || World.gat.GetInstanceMatricesBuffer() == null)
			{
				return;
			}
			_needsReupload = false;
			_entryList.Clear();
			foreach (GATStation activeStation in activeStations)
			{
				if (activeStation == null)
				{
					continue;
				}
				for (int j = 0; j < activeStation.SlotCount; j++)
				{
					Handle assignedHandle = activeStation.GetAssignedHandle(j);
					if (!assignedHandle.isNull)
					{
						ushort num = World.gat.ResolveHandle(assignedHandle);
						if (num != ushort.MaxValue)
						{
							var (position, rotation) = activeStation.GetWorldSlot(assignedHandle);
							_entryList.Add(new StationEntry
							{
								instanceIndex = num,
								position = position,
								rotation = rotation
							});
						}
					}
				}
			}
			if (_entryList.Count != 0)
			{
				int count = _entryList.Count;
				if (_entriesBuffer == null || _entriesBuffer.count < count)
				{
					_entriesBuffer?.Release();
					_entriesBuffer = new ComputeBuffer(Mathf.NextPowerOfTwo(count), 32);
				}
				_entriesBuffer.SetData(_entryList);
				stationPlacementShader.SetBuffer(_placeKernel, Constants.gatInstanceMatricesID, World.gat.GetInstanceMatricesBuffer());
				stationPlacementShader.SetBuffer(_placeKernel, Constants.stationEntriesID, _entriesBuffer);
				stationPlacementShader.SetInt(Constants.entryCountID, count);
				stationPlacementShader.Dispatch(_placeKernel, (count + 63) / 64, 1, 1);
			}
		}

		private void OnDestroy()
		{
			_entriesBuffer?.Release();
		}
	}
}
