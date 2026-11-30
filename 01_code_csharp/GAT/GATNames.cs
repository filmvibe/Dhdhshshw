using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;

namespace GAT
{
	[DefaultExecutionOrder(1100)]
	[DisallowMultipleComponent]
	public sealed class GATNames : MonoBehaviour, IWorldSerializationParticipant
	{
		private sealed class ActiveName
		{
			public Handle handle;

			public RectTransform labelRoot;
		}

		private const string WorldSerializationSectionId = "gat.names";

		private static readonly Vector3 OffscreenLabelPosition = new Vector3(-10000f, -10000f, 0f);

		[SerializeField]
		[Min(0f)]
		private int maxVisibleNames = 10;

		[SerializeField]
		private GameObject namePrefab;

		[SerializeField]
		private Transform nameContainer;

		[SerializeField]
		private Vector3 nameOffset = Vector3.up;

		[SerializeField]
		private Camera camera;

		[SerializeField]
		private AnimationCurve labelScaling = AnimationCurve.Linear(0f, 1f, 1f, 1f);

		[SerializeField]
		[Min(0f)]
		private float maxLabelDistance = 50f;

		[Header("Naming")]
		[SerializeField]
		private TMP_InputField namingField;

		[SerializeField]
		private GameObject namingFieldContainer;

		private readonly Dictionary<ushort, string> _names = new Dictionary<ushort, string>();

		private readonly List<ActiveName> _activeNames = new List<ActiveName>();

		private readonly List<ActiveName> _labelPool = new List<ActiveName>();

		private Handle _namingHandle = Handle.Null;

		private Handle _distantHoverHandle = Handle.Null;

		private Camera ActiveCamera
		{
			get
			{
				object obj;
				if (!(camera != null))
				{
					obj = PlayerController.hand?.Camera;
					if (obj == null)
					{
						return Camera.main;
					}
				}
				else
				{
					obj = camera;
				}
				return (Camera)obj;
			}
		}

		public int NamedInstanceCount => _names.Count;

		private void Awake()
		{
			namingField?.onSubmit.AddListener(OnNamingSubmitted);
			SetNamingFieldVisible(visible: false);
			EnsureLabelPoolSize();
		}

		private void OnEnable()
		{
			if (World.gat != null)
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
			}
			if (PlayerController.hand != null)
			{
				PlayerController.hand.onDistantHoverChanged += OnDistantHoverChanged;
				OnDistantHoverChanged();
			}
			if (World.playerController?.HeadpatTool != null)
			{
				World.playerController.HeadpatTool.onHeadpatModeChanged += OnHeadpatModeChanged;
			}
			TrimVisibleNames();
		}

		private void OnDisable()
		{
			if (World.gat != null)
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
			}
			if (PlayerController.hand != null)
			{
				PlayerController.hand.onDistantHoverChanged -= OnDistantHoverChanged;
			}
			if (World.playerController?.HeadpatTool != null)
			{
				World.playerController.HeadpatTool.onHeadpatModeChanged -= OnHeadpatModeChanged;
			}
			ClearActiveNames();
			_distantHoverHandle = Handle.Null;
			HideNamingField();
		}

		private void OnDestroy()
		{
			namingField?.onSubmit.RemoveListener(OnNamingSubmitted);
			DestroyLabelObjects();
		}

		private void LateUpdate()
		{
			TrimVisibleNames();
			Camera activeCamera = ActiveCamera;
			FakeGATManager fakeGATManager = World.fakeGATManager;
			for (int num = _activeNames.Count - 1; num >= 0; num--)
			{
				ActiveName activeName = _activeNames[num];
				Vector3 position;
				if (!TryGetName(activeName.handle, out var _) || World.gat == null || !World.gat.IsHandleValid(activeName.handle) || activeName.labelRoot == null)
				{
					RemoveActiveNameAt(num);
				}
				else if (fakeGATManager == null || !fakeGATManager.TryGetPosition(activeName.handle.stableIndex, out position))
				{
					activeName.labelRoot.gameObject.SetActive(value: false);
				}
				else if (UpdateLabelDistance(activeName, position, activeCamera))
				{
					PositionNameLabel(activeName.labelRoot, position + nameOffset, activeCamera);
				}
			}
		}

		private bool UpdateLabelDistance(ActiveName activeName, Vector3 worldPosition, Camera activeCamera)
		{
			if (activeCamera == null)
			{
				activeName.labelRoot.gameObject.SetActive(value: true);
				activeName.labelRoot.localScale = Vector3.one;
				return true;
			}
			float num = Vector3.Distance(activeCamera.transform.position, worldPosition);
			if (num > maxLabelDistance)
			{
				activeName.labelRoot.gameObject.SetActive(value: false);
				return false;
			}
			activeName.labelRoot.gameObject.SetActive(value: true);
			float time = ((maxLabelDistance > 0f) ? (num / maxLabelDistance) : 0f);
			float num2 = ((labelScaling != null) ? labelScaling.Evaluate(time) : 1f);
			activeName.labelRoot.localScale = Vector3.one * num2;
			return true;
		}

		private static void PositionNameLabel(RectTransform labelRoot, Vector3 worldPosition, Camera activeCamera)
		{
			Canvas componentInParent = labelRoot.GetComponentInParent<Canvas>();
			RectTransform rectTransform = labelRoot.parent as RectTransform;
			if (componentInParent != null && componentInParent.renderMode != RenderMode.WorldSpace && rectTransform != null && activeCamera != null)
			{
				Vector3 vector = activeCamera.WorldToScreenPoint(worldPosition);
				if (vector.z < 0f)
				{
					labelRoot.gameObject.SetActive(value: false);
					return;
				}
				Camera cam = ((componentInParent.renderMode != RenderMode.ScreenSpaceOverlay) ? componentInParent.worldCamera : null);
				if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, vector, cam, out var localPoint))
				{
					labelRoot.anchoredPosition = localPoint;
					labelRoot.localRotation = Quaternion.identity;
					return;
				}
			}
			labelRoot.position = worldPosition;
			if (activeCamera != null)
			{
				labelRoot.rotation = Tools.SafeLookRotation(worldPosition - activeCamera.transform.position, activeCamera.transform.up);
			}
		}

		public bool TryGetName(Handle handle, out string name)
		{
			if (handle.isNull)
			{
				name = null;
				return false;
			}
			if (_names.TryGetValue(handle.stableIndex, out name))
			{
				return !string.IsNullOrEmpty(name);
			}
			return false;
		}

		public bool SetName(Handle handle, string name)
		{
			if (World.gat == null || handle.isNull || !World.gat.IsHandleValid(handle))
			{
				return false;
			}
			string text = name?.Trim();
			if (string.IsNullOrEmpty(text))
			{
				_names.Remove(handle.stableIndex);
				RemoveActiveName(handle);
			}
			else
			{
				_names[handle.stableIndex] = text;
				if (_distantHoverHandle == handle)
				{
					AddActiveName(handle);
				}
			}
			if (_namingHandle == handle && namingField != null)
			{
				namingField.text = text ?? string.Empty;
			}
			return true;
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("gat.names", this, 110, SaveWorldSerialization, LoadWorldSerialization);
			}
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanWrite)
			{
				throw new ArgumentException("A writable stream is required.", "stream");
			}
			using (BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.WriteSerializationMagic(binaryWriter, 78, 65, 77);
				binaryWriter.Write(_names.Count);
				foreach (KeyValuePair<ushort, string> name in _names)
				{
					binaryWriter.Write(name.Key);
					byte[] bytes = Encoding.UTF8.GetBytes(name.Value ?? string.Empty);
					binaryWriter.Write(bytes.Length);
					binaryWriter.Write(bytes);
				}
			}
			yield break;
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanRead)
			{
				throw new ArgumentException("A readable stream is required.", "stream");
			}
			using (BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.ReadSerializationMagic(binaryReader, stream, 78, 65, 77, "GAT names section");
				int num = binaryReader.ReadInt32();
				if (num < 0 || num > 65535)
				{
					throw new InvalidDataException("GAT names section contains an invalid name count.");
				}
				_names.Clear();
				for (int i = 0; i < num; i++)
				{
					ushort num2 = binaryReader.ReadUInt16();
					int num3 = binaryReader.ReadInt32();
					if (num2 == ushort.MaxValue || num3 < 0 || num3 > stream.Length - stream.Position)
					{
						throw new InvalidDataException("GAT names section contains invalid name data.");
					}
					string value = Encoding.UTF8.GetString(binaryReader.ReadBytes(num3)).Trim();
					Handle handle = new Handle
					{
						stableIndex = num2
					};
					if (!World.gat || !World.gat.IsHandleValid(handle) || string.IsNullOrEmpty(value) || !_names.TryAdd(num2, value))
					{
						throw new InvalidDataException("GAT names section contains an invalid or duplicate name.");
					}
				}
				ClearActiveNames();
			}
			yield break;
		}

		private void OnDistantHoverChanged()
		{
			HandService hand = PlayerController.hand;
			if (!(hand == null) && hand.TryGetDistantHoverHandle(out var targetHandle, out var _, out var _))
			{
				_distantHoverHandle = targetHandle;
				if (TryGetName(_distantHoverHandle, out var _))
				{
					AddActiveName(_distantHoverHandle);
				}
			}
		}

		private void OnHeadpatModeChanged(bool active)
		{
			if (active)
			{
				ShowNamingField();
			}
			else
			{
				HideNamingField();
			}
		}

		private void OnNamingSubmitted(string submittedName)
		{
			if (!_namingHandle.isNull)
			{
				SetName(_namingHandle, submittedName);
			}
		}

		private void ShowNamingField()
		{
			if (!(namingField == null))
			{
				if (!TryGetHandCarriedHandle(out var handle))
				{
					HideNamingField();
					return;
				}
				_namingHandle = handle;
				namingField.text = (TryGetName(handle, out var text) ? text : string.Empty);
				SetNamingFieldVisible(visible: true);
			}
		}

		private void HideNamingField()
		{
			_namingHandle = Handle.Null;
			SetNamingFieldVisible(visible: false);
		}

		private void SetNamingFieldVisible(bool visible)
		{
			namingFieldContainer?.SetActive(visible);
		}

		private bool TryGetHandCarriedHandle(out Handle handle)
		{
			handle = Handle.Null;
			HandService hand = PlayerController.hand;
			if (hand == null || !hand.TryGetWorldCarryAssignment(0, out var assignment) || assignment.kind != HandService.WorldCarryKind.GATInstance)
			{
				return false;
			}
			handle = assignment.handle;
			if (!handle.isNull && World.gat != null)
			{
				return World.gat.IsHandleValid(handle);
			}
			return false;
		}

		private void AddActiveName(Handle handle)
		{
			if (!TryGetName(handle, out var text) || maxVisibleNames <= 0)
			{
				return;
			}
			for (int i = 0; i < _activeNames.Count; i++)
			{
				if (!(_activeNames[i].handle != handle))
				{
					TMP_Text label = GetLabel(_activeNames[i].labelRoot);
					if (label != null)
					{
						label.text = text;
					}
					return;
				}
			}
			FakeGATManager fakeGATManager = World.fakeGATManager;
			if (fakeGATManager == null)
			{
				return;
			}
			while (_activeNames.Count >= maxVisibleNames)
			{
				int num = FindFarthestActiveName();
				if (num < 0)
				{
					return;
				}
				RemoveActiveNameAt(num);
			}
			if (_labelPool.Count != 0 && fakeGATManager.RegisterHandle(handle))
			{
				ActiveName activeName = _labelPool[_labelPool.Count - 1];
				_labelPool.RemoveAt(_labelPool.Count - 1);
				TMP_Text label2 = GetLabel(activeName.labelRoot);
				if (label2 == null)
				{
					fakeGATManager.UnregisterHandle(handle);
					ReturnLabelToPool(activeName);
					return;
				}
				activeName.handle = handle;
				label2.text = text;
				label2.enabled = true;
				activeName.labelRoot.localScale = Vector3.one;
				MoveLabelOffscreen(activeName.labelRoot);
				activeName.labelRoot.gameObject.SetActive(value: true);
				label2.gameObject.SetActive(value: true);
				_activeNames.Add(activeName);
				TrimVisibleNames();
			}
		}

		private void EnsureLabelPoolSize()
		{
			while (_activeNames.Count + _labelPool.Count < Mathf.Max(0, maxVisibleNames))
			{
				ActiveName activeName = CreatePooledLabel();
				if (activeName == null)
				{
					break;
				}
				_labelPool.Add(activeName);
			}
		}

		private ActiveName CreatePooledLabel()
		{
			if (namePrefab == null)
			{
				Debug.LogWarning("[GATNames] A name prefab is required to display GAT names.", this);
				return null;
			}
			GameObject gameObject = ((nameContainer != null) ? UnityEngine.Object.Instantiate(namePrefab, nameContainer) : UnityEngine.Object.Instantiate(namePrefab));
			RectTransform rectTransform = gameObject.transform as RectTransform;
			if (rectTransform == null || rectTransform.childCount == 0 || rectTransform.GetChild(0).childCount == 0)
			{
				Debug.LogWarning("[GATNames] The name prefab must have a RectTransform root whose first direct grandchild contains a TMP_Text.", this);
				UnityEngine.Object.Destroy(gameObject);
				return null;
			}
			TMP_Text label = GetLabel(rectTransform);
			if (label == null)
			{
				Debug.LogWarning("[GATNames] The name prefab's first direct grandchild must contain a TMP_Text.", this);
				UnityEngine.Object.Destroy(gameObject);
				return null;
			}
			gameObject.SetActive(value: true);
			label.gameObject.SetActive(value: true);
			label.enabled = true;
			label.raycastTarget = false;
			rectTransform.localScale = Vector3.one;
			MoveLabelOffscreen(rectTransform);
			gameObject.SetActive(value: false);
			return new ActiveName
			{
				labelRoot = rectTransform
			};
		}

		private void RemoveActiveName(Handle handle)
		{
			for (int num = _activeNames.Count - 1; num >= 0; num--)
			{
				if (_activeNames[num].handle == handle)
				{
					RemoveActiveNameAt(num);
				}
			}
		}

		private void RemoveActiveNameAt(int index)
		{
			ActiveName activeName = _activeNames[index];
			_activeNames.RemoveAt(index);
			World.fakeGATManager?.UnregisterHandle(activeName.handle);
			ReturnLabelToPool(activeName);
		}

		private void ClearActiveNames()
		{
			while (_activeNames.Count > 0)
			{
				RemoveActiveNameAt(_activeNames.Count - 1);
			}
		}

		private void ReturnLabelToPool(ActiveName activeName)
		{
			if (!(activeName.labelRoot == null))
			{
				activeName.handle = Handle.Null;
				TMP_Text label = GetLabel(activeName.labelRoot);
				if (label != null)
				{
					label.text = string.Empty;
				}
				activeName.labelRoot.localScale = Vector3.one;
				MoveLabelOffscreen(activeName.labelRoot);
				activeName.labelRoot.gameObject.SetActive(value: false);
				_labelPool.Add(activeName);
			}
		}

		private void DestroyLabelObjects()
		{
			DestroyLabels(_activeNames);
			DestroyLabels(_labelPool);
			_activeNames.Clear();
			_labelPool.Clear();
		}

		private static void DestroyLabels(List<ActiveName> labels)
		{
			for (int num = labels.Count - 1; num >= 0; num--)
			{
				if (labels[num].labelRoot != null)
				{
					UnityEngine.Object.Destroy(labels[num].labelRoot.gameObject);
				}
			}
		}

		private static TMP_Text GetLabel(RectTransform labelRoot)
		{
			if (labelRoot == null || labelRoot.childCount == 0)
			{
				return null;
			}
			Transform child = labelRoot.GetChild(0);
			if (child.childCount == 0)
			{
				return null;
			}
			return child.GetChild(0).GetComponent<TMP_Text>();
		}

		private static void MoveLabelOffscreen(RectTransform labelRoot)
		{
			Canvas componentInParent = labelRoot.GetComponentInParent<Canvas>();
			RectTransform rectTransform = labelRoot.parent as RectTransform;
			if (componentInParent != null && componentInParent.renderMode != RenderMode.WorldSpace && rectTransform != null)
			{
				labelRoot.anchoredPosition = new Vector2(OffscreenLabelPosition.x, OffscreenLabelPosition.y);
				labelRoot.localRotation = Quaternion.identity;
			}
			else
			{
				labelRoot.position = OffscreenLabelPosition;
			}
		}

		private void TrimVisibleNames()
		{
			while (_activeNames.Count > Mathf.Max(0, maxVisibleNames))
			{
				RemoveActiveNameAt(FindFarthestActiveName());
			}
		}

		private int FindFarthestActiveName()
		{
			Camera activeCamera = ActiveCamera;
			Vector3 vector = ((activeCamera != null) ? activeCamera.transform.position : Vector3.zero);
			int num = -1;
			int num2 = -1;
			float num3 = float.NegativeInfinity;
			for (int i = 0; i < _activeNames.Count; i++)
			{
				if (!GetActiveNamePosition(_activeNames[i].handle, out var position))
				{
					if (num2 < 0)
					{
						num2 = i;
					}
					continue;
				}
				float sqrMagnitude = (position - vector).sqrMagnitude;
				if (sqrMagnitude > num3)
				{
					num3 = sqrMagnitude;
					num = i;
				}
			}
			if (num < 0)
			{
				return num2;
			}
			return num;
		}

		private bool GetActiveNamePosition(Handle handle, out Vector3 position)
		{
			if (World.fakeGATManager != null && World.fakeGATManager.TryGetPosition(handle.stableIndex, out position))
			{
				return true;
			}
			position = Vector3.zero;
			return false;
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			if (!handle.isNull)
			{
				_names.Remove(handle.stableIndex);
				RemoveActiveName(handle);
				if (_distantHoverHandle == handle)
				{
					_distantHoverHandle = Handle.Null;
				}
				if (_namingHandle == handle)
				{
					HideNamingField();
				}
			}
		}
	}
}
