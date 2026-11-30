using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;

namespace GAT
{
	public sealed class WorldSerializer : MonoBehaviour
	{
		private sealed class Registration
		{
			public string id;

			public int order;

			public MonoBehaviour owner;

			public WorldSerializationSaveDelegate save;

			public WorldSerializationLoadDelegate load;
		}

		private sealed class SectionData
		{
			public string id;

			public byte[] payload;
		}

		private sealed class ParsedFile
		{
			public readonly List<SectionData> sections = new List<SectionData>();
		}

		internal sealed class PauseState
		{
			public MonoBehaviour owner;

			public bool wasEnabled;
		}

		public sealed class WorldPauseScope : IDisposable
		{
			private WorldSerializer serializer;

			internal readonly List<PauseState> pauseStates;

			internal readonly bool wasStatusActive;

			internal readonly string previousStatus;

			internal WorldPauseScope(WorldSerializer serializer, List<PauseState> pauseStates, bool wasStatusActive, string previousStatus)
			{
				this.serializer = serializer;
				this.pauseStates = pauseStates;
				this.wasStatusActive = wasStatusActive;
				this.previousStatus = previousStatus;
			}

			public void Dispose()
			{
				if (!(serializer == null))
				{
					serializer.EndWorldPause(this);
					serializer = null;
				}
			}
		}

		private const byte MagicW = 87;

		private const byte MagicS = 83;

		private const byte MagicD = 68;

		private const int MaxSectionIdBytes = 256;

		private readonly List<Registration> registrations = new List<Registration>();

		private readonly Dictionary<string, Registration> registrationsById = new Dictionary<string, Registration>(StringComparer.Ordinal);

		[SerializeField]
		private TMP_Text worldSerializerText;

		[Header("Audio")]
		[SerializeField]
		private AudioClip saveAudioClip;

		[SerializeField]
		private AudioClip loadAudioClip;

		private Coroutine operation;

		private WorldPauseScope worldPauseScope;

		public bool IsBusy
		{
			get
			{
				if (operation == null)
				{
					return worldPauseScope != null;
				}
				return true;
			}
		}

		public bool isLoadingInProgress { get; private set; }

		private void Awake()
		{
			DiscoverParticipants();
		}

		private void Start()
		{
			DiscoverParticipants();
		}

		public void Register(string id, MonoBehaviour owner, int order, WorldSerializationSaveDelegate save, WorldSerializationLoadDelegate load)
		{
			if (string.IsNullOrEmpty(id))
			{
				throw new ArgumentException("A serialization section id is required.", "id");
			}
			if (owner == null)
			{
				throw new ArgumentNullException("owner");
			}
			if (save == null)
			{
				throw new ArgumentNullException("save");
			}
			if (load == null)
			{
				throw new ArgumentNullException("load");
			}
			if (registrationsById.TryGetValue(id, out var value))
			{
				if (value.owner != owner)
				{
					throw new InvalidOperationException("Serialization section '" + id + "' is already registered by another component.");
				}
				value.order = order;
				value.save = save;
				value.load = load;
				return;
			}
			Registration registration = new Registration
			{
				id = id,
				order = order,
				owner = owner,
				save = save,
				load = load
			};
			registrations.Add(registration);
			registrationsById.Add(id, registration);
			registrations.Sort((Registration left, Registration right) =>
			{
				int num = left.order.CompareTo(right.order);
				return (num == 0) ? string.CompareOrdinal(left.id, right.id) : num;
			});
		}

		public void Save(string mapName, Action<bool> onComplete = null)
		{
			StartOperation(SaveRoutine(mapName, onComplete), onComplete);
		}

		public void Load(string mapName, Action<bool> onComplete = null)
		{
			StartOperation(LoadRoutine(mapName, onComplete), onComplete);
		}

		public WorldPauseScope BeginWorldPause(string status)
		{
			if (IsBusy)
			{
				throw new InvalidOperationException("A world operation is already in progress.");
			}
			DiscoverParticipants();
			bool wasStatusActive = worldSerializerText != null && worldSerializerText.gameObject.activeSelf;
			string previousStatus = ((worldSerializerText != null) ? worldSerializerText.text : null);
			if (worldSerializerText != null)
			{
				worldSerializerText.text = status;
				worldSerializerText.gameObject.SetActive(value: true);
			}
			isLoadingInProgress = true;
			worldPauseScope = new WorldPauseScope(this, PauseParticipants(), wasStatusActive, previousStatus);
			return worldPauseScope;
		}

		private void StartOperation(IEnumerator routine, Action<bool> onComplete)
		{
			if (IsBusy)
			{
				Debug.LogWarning("[WorldSerializer] Save or load is already in progress.");
				onComplete?.Invoke(obj: false);
			}
			else
			{
				operation = StartCoroutine(RunOperation(routine, onComplete));
			}
		}

		private void EndWorldPause(WorldPauseScope scope)
		{
			if (worldPauseScope == scope)
			{
				RestoreParticipants(scope.pauseStates);
				if (worldSerializerText != null)
				{
					worldSerializerText.text = scope.previousStatus;
					worldSerializerText.gameObject.SetActive(scope.wasStatusActive);
				}
				isLoadingInProgress = false;
				worldPauseScope = null;
			}
		}

		private IEnumerator RunOperation(IEnumerator routine, Action<bool> onComplete)
		{
			bool success = false;
			Exception failure = null;
			while (true)
			{
				object obj = null;
				bool flag;
				try
				{
					flag = routine.MoveNext();
					if (flag)
					{
						obj = routine.Current;
					}
				}
				catch (Exception ex)
				{
					failure = ex;
					break;
				}
				if (!flag)
				{
					success = true;
					break;
				}
				yield return obj;
			}
			if (failure != null)
			{
				Debug.LogException(failure);
			}
			operation = null;
			onComplete?.Invoke(success);
		}

		private IEnumerator SaveRoutine(string mapName, Action<bool> onComplete)
		{
			ValidateMapName(mapName);
			World.soundManager?.PlayOneShot(saveAudioClip, 0.7f);
			bool wasWorldSerializerTextActive = worldSerializerText != null && worldSerializerText.gameObject.activeSelf;
			if (worldSerializerText != null)
			{
				worldSerializerText.text = "Saving...";
				worldSerializerText.gameObject.SetActive(value: true);
			}
			FadeUI fadeUI = World.fadeUI;
			if (fadeUI != null)
			{
				bool fadeComplete = false;
				fadeUI.FadeToBlack(() =>
				{
					fadeComplete = true;
				}, 3f);
				while (!fadeComplete)
				{
					yield return null;
				}
			}
			Exception failure = null;
			IEnumerator saveRoutine = SaveSectionsRoutine(mapName);
			while (true)
			{
				object obj = null;
				bool flag;
				try
				{
					flag = saveRoutine.MoveNext();
					if (flag)
					{
						obj = saveRoutine.Current;
					}
				}
				catch (Exception ex)
				{
					failure = ex;
					break;
				}
				if (!flag)
				{
					break;
				}
				yield return obj;
			}
			if (fadeUI != null)
			{
				bool fadeComplete2 = false;
				fadeUI.FadeFromBlack(() =>
				{
					fadeComplete2 = true;
				});
				while (!fadeComplete2)
				{
					yield return null;
				}
			}
			if (worldSerializerText != null)
			{
				worldSerializerText.gameObject.SetActive(wasWorldSerializerTextActive);
			}
			if (failure != null)
			{
				throw failure;
			}
		}

		private IEnumerator SaveSectionsRoutine(string mapName)
		{
			List<PauseState> pauseStates = null;
			try
			{
				pauseStates = PauseParticipants();
				List<SectionData> sections = new List<SectionData>(registrations.Count);
				for (int i = 0; i < registrations.Count; i++)
				{
					Registration registration = registrations[i];
					using MemoryStream stream = new MemoryStream();
					IEnumerator save = registration.save(stream);
					if (save != null)
					{
						while (save.MoveNext())
						{
							yield return save.Current;
						}
					}
					sections.Add(new SectionData
					{
						id = registration.id,
						payload = stream.ToArray()
					});
				}
				RestoreParticipants(pauseStates);
				string path = GetPath(mapName);
				Task writeTask = Task.Run(() =>
				{
					WriteFile(path, sections);
				});
				yield return WaitForTask(writeTask);
				ThrowIfTaskFailed(writeTask);
			}
			finally
			{
				RestoreParticipants(pauseStates);
			}
		}

		private IEnumerator LoadRoutine(string mapName, Action<bool> onComplete)
		{
			ValidateMapName(mapName);
			World.soundManager?.PlayOneShot(loadAudioClip, 0.7f);
			bool wasWorldSerializerTextActive = worldSerializerText != null && worldSerializerText.gameObject.activeSelf;
			if (worldSerializerText != null)
			{
				worldSerializerText.text = "Loading...";
				worldSerializerText.gameObject.SetActive(value: true);
			}
			FadeUI fadeUI = World.fadeUI;
			if (fadeUI != null)
			{
				bool fadeComplete = false;
				fadeUI.FadeToBlack(() =>
				{
					fadeComplete = true;
				}, 3f);
				while (!fadeComplete)
				{
					yield return null;
				}
			}
			Exception failure = null;
			IEnumerator loadRoutine = LoadSectionsRoutine(mapName);
			while (true)
			{
				object obj = null;
				bool flag;
				try
				{
					flag = loadRoutine.MoveNext();
					if (flag)
					{
						obj = loadRoutine.Current;
					}
				}
				catch (Exception ex)
				{
					failure = ex;
					break;
				}
				if (!flag)
				{
					break;
				}
				yield return obj;
			}
			if (fadeUI != null)
			{
				bool fadeComplete2 = false;
				fadeUI.FadeFromBlack(() =>
				{
					fadeComplete2 = true;
				});
				while (!fadeComplete2)
				{
					yield return null;
				}
			}
			if (worldSerializerText != null)
			{
				worldSerializerText.gameObject.SetActive(wasWorldSerializerTextActive);
			}
			if (failure != null)
			{
				throw failure;
			}
		}

		private IEnumerator LoadSectionsRoutine(string mapName)
		{
			string path = GetPath(mapName);
			Task<ParsedFile> readTask = Task.Run(() => ReadFile(path));
			yield return WaitForTask(readTask);
			ThrowIfTaskFailed(readTask);
			ParsedFile file = readTask.Result;
			yield return null;
			NavManager navManager = World.navManager;
			isLoadingInProgress = true;
			List<PauseState> pauseStates = null;
			try
			{
				World.commandService?.ClearForWorldLoad();
				World.playerController?.ClearCarriedStateForWorldLoad();
				navManager?.InvalidateAllFlowFields();
				pauseStates = PauseParticipants();
				if (navManager != null)
				{
					yield return navManager.WaitForWorldLoadClear();
				}
				for (int i = 0; i < registrations.Count; i++)
				{
					Registration registration = registrations[i];
					SectionData sectionData = FindSection(file, registration.id);
					if (sectionData == null)
					{
						continue;
					}
					using MemoryStream stream = new MemoryStream(sectionData.payload, writable: false);
					IEnumerator load = registration.load(stream);
					if (load != null)
					{
						while (load.MoveNext())
						{
							yield return load.Current;
						}
					}
				}
				World.gatUtilities?.ClearAllFlowFieldIndices();
				yield return null;
			}
			finally
			{
				WorldSerializer worldSerializer = this;
				RestoreParticipants(pauseStates);
				worldSerializer.isLoadingInProgress = false;
			}
		}

		private void DiscoverParticipants()
		{
			MonoBehaviour[] array = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i] is IWorldSerializationParticipant worldSerializationParticipant)
				{
					worldSerializationParticipant.RegisterWorldSerialization(this);
				}
			}
		}

		private List<PauseState> PauseParticipants()
		{
			List<PauseState> list = new List<PauseState>(registrations.Count);
			HashSet<MonoBehaviour> hashSet = new HashSet<MonoBehaviour>();
			for (int i = 0; i < registrations.Count; i++)
			{
				MonoBehaviour owner = registrations[i].owner;
				if (!(owner == null) && hashSet.Add(owner))
				{
					list.Add(new PauseState
					{
						owner = owner,
						wasEnabled = owner.enabled
					});
					if (owner.enabled)
					{
						owner.enabled = false;
					}
				}
			}
			return list;
		}

		private static void RestoreParticipants(List<PauseState> states)
		{
			if (states == null)
			{
				return;
			}
			for (int i = 0; i < states.Count; i++)
			{
				PauseState pauseState = states[i];
				if (pauseState.owner != null)
				{
					pauseState.owner.enabled = pauseState.wasEnabled;
				}
			}
		}

		private static SectionData FindSection(ParsedFile file, string id)
		{
			for (int i = 0; i < file.sections.Count; i++)
			{
				if (string.Equals(file.sections[i].id, id, StringComparison.Ordinal))
				{
					return file.sections[i];
				}
			}
			return null;
		}

		private static IEnumerator WaitForTask(Task task)
		{
			while (!task.IsCompleted)
			{
				yield return null;
			}
		}

		private static void ThrowIfTaskFailed(Task task)
		{
			if (task.IsCanceled)
			{
				throw new OperationCanceledException();
			}
			if (task.IsFaulted)
			{
				throw task.Exception?.GetBaseException() ?? new InvalidOperationException("Background serialization task failed.");
			}
		}

		private static void ValidateMapName(string mapName)
		{
			if (string.IsNullOrWhiteSpace(mapName))
			{
				throw new ArgumentException("A map name is required.", "mapName");
			}
			if (mapName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
			{
				throw new ArgumentException("The map name contains invalid filename characters.", "mapName");
			}
		}

		private static string GetPath(string mapName)
		{
			return Path.Combine(Application.persistentDataPath, mapName + ".world");
		}

		private static void WriteFile(string path, List<SectionData> sections)
		{
			string directoryName = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(directoryName))
			{
				Directory.CreateDirectory(directoryName);
			}
			using MemoryStream memoryStream = new MemoryStream();
			using BinaryWriter binaryWriter = new BinaryWriter(memoryStream, Encoding.UTF8, leaveOpen: true);
			binaryWriter.Write((byte)87);
			binaryWriter.Write((byte)83);
			binaryWriter.Write((byte)68);
			binaryWriter.Write(sections.Count);
			for (int i = 0; i < sections.Count; i++)
			{
				SectionData sectionData = sections[i];
				byte[] bytes = Encoding.UTF8.GetBytes(sectionData.id);
				if (bytes.Length == 0 || bytes.Length > 256)
				{
					throw new InvalidDataException("Invalid serialization section id '" + sectionData.id + "'.");
				}
				byte[] array = sectionData.payload ?? Array.Empty<byte>();
				binaryWriter.Write(bytes.Length);
				binaryWriter.Write(bytes);
				binaryWriter.Write(array.Length);
				binaryWriter.Write(array);
			}
			binaryWriter.Flush();
			File.WriteAllBytes(path, memoryStream.ToArray());
		}

		private static ParsedFile ReadFile(string path)
		{
			if (!File.Exists(path))
			{
				throw new FileNotFoundException("World save file was not found.", path);
			}
			using MemoryStream memoryStream = new MemoryStream(File.ReadAllBytes(path), writable: false);
			using BinaryReader binaryReader = new BinaryReader(memoryStream, Encoding.UTF8, leaveOpen: true);
			if (memoryStream.Length < 7 || binaryReader.ReadByte() != 87 || binaryReader.ReadByte() != 83 || binaryReader.ReadByte() != 68)
			{
				throw new InvalidDataException("Invalid world save header.");
			}
			int num = binaryReader.ReadInt32();
			if (num < 0)
			{
				throw new InvalidDataException("Invalid world save section count.");
			}
			ParsedFile parsedFile = new ParsedFile();
			for (int i = 0; i < num; i++)
			{
				int num2 = binaryReader.ReadInt32();
				if (num2 <= 0 || num2 > 256 || num2 > memoryStream.Length - memoryStream.Position)
				{
					throw new InvalidDataException("Invalid world save section id length.");
				}
				string text = Encoding.UTF8.GetString(binaryReader.ReadBytes(num2));
				int num3 = binaryReader.ReadInt32();
				if (num3 < 0 || num3 > memoryStream.Length - memoryStream.Position)
				{
					throw new InvalidDataException("Invalid world save section '" + text + "'.");
				}
				if (FindSection(parsedFile, text) != null)
				{
					throw new InvalidDataException("Duplicate world save section '" + text + "'.");
				}
				parsedFile.sections.Add(new SectionData
				{
					id = text,
					payload = binaryReader.ReadBytes(num3)
				});
			}
			if (memoryStream.Position != memoryStream.Length)
			{
				throw new InvalidDataException("World save contains trailing data.");
			}
			return parsedFile;
		}
	}
}
