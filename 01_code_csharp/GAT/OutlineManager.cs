using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class OutlineManager : MonoBehaviour
	{
		public struct OutlineRendererEntry
		{
			public Renderer renderer;

			public Color color;

			public float thicknessMultiplier;
		}

		private struct GroupStyle
		{
			public Color color;

			public float thicknessMultiplier;
		}

		private readonly Dictionary<List<Renderer>, GroupStyle> _groups = new Dictionary<List<Renderer>, GroupStyle>();

		private readonly List<OutlineRendererEntry> _mergedEntries = new List<OutlineRendererEntry>();

		private bool _entriesDirty = true;

		public static OutlineManager Instance { get; private set; }

		public IReadOnlyList<OutlineRendererEntry> Entries
		{
			get
			{
				RebuildEntriesIfNeeded();
				return _mergedEntries;
			}
		}

		public int Count
		{
			get
			{
				RebuildEntriesIfNeeded();
				return _mergedEntries.Count;
			}
		}

		private void Awake()
		{
			if (Instance != null && Instance != this)
			{
				Debug.LogWarning("[OutlineManager] Multiple instances detected; replacing.");
			}
			Instance = this;
		}

		private void OnDestroy()
		{
			if (Instance == this)
			{
				Instance = null;
			}
		}

		public void SetRendererGroupOutline(List<Renderer> renderers, Color? color, float? thicknessMultiplier = 1f)
		{
			if (renderers == null)
			{
				return;
			}
			if (!color.HasValue || renderers.Count == 0)
			{
				if (_groups.Remove(renderers))
				{
					_entriesDirty = true;
				}
			}
			else
			{
				float thicknessMultiplier2 = Mathf.Max(0f, thicknessMultiplier ?? 1f);
				_groups[renderers] = new GroupStyle
				{
					color = color.Value,
					thicknessMultiplier = thicknessMultiplier2
				};
				_entriesDirty = true;
			}
		}

		public void Clear()
		{
			if (_groups.Count != 0)
			{
				_groups.Clear();
				_entriesDirty = true;
			}
		}

		private void RebuildEntriesIfNeeded()
		{
			if (!_entriesDirty)
			{
				return;
			}
			_mergedEntries.Clear();
			foreach (KeyValuePair<List<Renderer>, GroupStyle> group in _groups)
			{
				List<Renderer> key = group.Key;
				GroupStyle value = group.Value;
				if (key == null)
				{
					continue;
				}
				for (int i = 0; i < key.Count; i++)
				{
					Renderer renderer = key[i];
					if (!(renderer == null))
					{
						_mergedEntries.Add(new OutlineRendererEntry
						{
							renderer = renderer,
							color = value.color,
							thicknessMultiplier = value.thicknessMultiplier
						});
					}
				}
			}
			_entriesDirty = false;
		}
	}
}
