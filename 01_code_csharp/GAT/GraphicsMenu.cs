using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	public sealed class GraphicsMenu : MonoBehaviour
	{
		private struct GraphicsSettings
		{
			public int fullscreenMode;

			public int resolutionWidth;

			public int resolutionHeight;

			public float fov;

			public int viewDistance;

			public int quality;

			public bool vsync;
		}

		private const string LegacyFullscreenKey = "GAT.Graphics.Fullscreen";

		private const string FullscreenModeKey = "GAT.Graphics.FullscreenMode";

		private const string ResolutionWidthKey = "GAT.Graphics.ResolutionWidth";

		private const string ResolutionHeightKey = "GAT.Graphics.ResolutionHeight";

		private const string ViewDistanceKey = "GAT.Graphics.ViewDistance";

		private const string QualityKey = "GAT.Graphics.Quality";

		private const string FovKey = "GAT.Graphics.Fov";

		private const string VsyncKey = "GAT.Graphics.Vsync";

		private const float MinFov = 60f;

		private const float MaxFov = 120f;

		private static readonly int[] ViewDistanceLodCounts = new int[3] { 2, 3, 5 };

		private static readonly float[] ViewDistanceMultipliers = new float[3] { 0.6f, 1f, 1.6f };

		private static readonly string[] FullscreenNames = new string[3] { "Fullscreen", "Windowed", "Borderless" };

		private static readonly string[] ViewDistanceNames = new string[3] { "low", "normal", "far" };

		private static readonly FullScreenMode[] FullscreenModes = new FullScreenMode[3]
		{
			FullScreenMode.ExclusiveFullScreen,
			FullScreenMode.Windowed,
			FullScreenMode.FullScreenWindow
		};

		private static readonly string[] QualityNames = new string[3] { "potato", "normal", "epic" };

		[SerializeField]
		private TMP_Dropdown fullscreen;

		[SerializeField]
		private TMP_Dropdown resolution;

		[SerializeField]
		private Slider fov;

		[SerializeField]
		private TMP_Text fovValue;

		[SerializeField]
		private TMP_Dropdown viewDistance;

		[SerializeField]
		private TMP_Dropdown quality;

		[SerializeField]
		private Toggle vsync;

		private Resolution[] _availableResolutions = Array.Empty<Resolution>();

		private GraphicsSettings _originalSettings;

		private GraphicsSettings _pendingSettings;

		private bool _initialized;

		private bool _suppressCallbacks;

		public bool HasUnconfirmedChanges
		{
			get
			{
				if (_initialized)
				{
					return !SettingsEqual(_originalSettings, _pendingSettings);
				}
				return false;
			}
		}

		internal static void LoadSavedSettings()
		{
			if (HasSavedSettings())
			{
				ApplySettings(ReadSavedSettings(ReadRuntimeSettings()));
			}
		}

		private static bool HasSavedSettings()
		{
			if (!PlayerPrefs.HasKey("GAT.Graphics.FullscreenMode") && !PlayerPrefs.HasKey("GAT.Graphics.Fullscreen") && !PlayerPrefs.HasKey("GAT.Graphics.ResolutionWidth") && !PlayerPrefs.HasKey("GAT.Graphics.ResolutionHeight") && !PlayerPrefs.HasKey("GAT.Graphics.ViewDistance") && !PlayerPrefs.HasKey("GAT.Graphics.Quality") && !PlayerPrefs.HasKey("GAT.Graphics.Fov"))
			{
				return PlayerPrefs.HasKey("GAT.Graphics.Vsync");
			}
			return true;
		}

		private void Awake()
		{
			if (fullscreen != null)
			{
				fullscreen.onValueChanged.AddListener(OnFullscreenChanged);
			}
			if (resolution != null)
			{
				resolution.onValueChanged.AddListener(OnResolutionChanged);
			}
			if (fov != null)
			{
				fov.onValueChanged.AddListener(OnFovChanged);
			}
			if (viewDistance != null)
			{
				viewDistance.onValueChanged.AddListener(OnViewDistanceChanged);
			}
			if (quality != null)
			{
				quality.onValueChanged.AddListener(OnQualityChanged);
			}
			if (vsync != null)
			{
				vsync.onValueChanged.AddListener(OnVsyncChanged);
			}
			BuildResolutionOptions();
			BuildChoiceOptions();
		}

		private void OnEnable()
		{
			Initialize();
		}

		private void OnDestroy()
		{
			if (fullscreen != null)
			{
				fullscreen.onValueChanged.RemoveListener(OnFullscreenChanged);
			}
			if (resolution != null)
			{
				resolution.onValueChanged.RemoveListener(OnResolutionChanged);
			}
			if (fov != null)
			{
				fov.onValueChanged.RemoveListener(OnFovChanged);
			}
			if (viewDistance != null)
			{
				viewDistance.onValueChanged.RemoveListener(OnViewDistanceChanged);
			}
			if (quality != null)
			{
				quality.onValueChanged.RemoveListener(OnQualityChanged);
			}
			if (vsync != null)
			{
				vsync.onValueChanged.RemoveListener(OnVsyncChanged);
			}
		}

		public void Accept()
		{
			PromptToSave(null, forcePrompt: true);
		}

		public void PromptToSave(Action afterDecision)
		{
			PromptToSave(afterDecision, forcePrompt: false);
		}

		private void PromptToSave(Action afterDecision, bool forcePrompt)
		{
			if (!forcePrompt && !HasUnconfirmedChanges)
			{
				afterDecision?.Invoke();
				return;
			}
			PromptUI promptUI = World.promptUI;
			if (promptUI == null)
			{
				ResetChanges();
				afterDecision?.Invoke();
				return;
			}
			promptUI.Prompt(alert: false, "Save changes?", (bool consent) =>
			{
				if (consent)
				{
					SaveChanges();
				}
				else
				{
					ResetChanges();
				}
				afterDecision?.Invoke();
			});
		}

		private void Initialize()
		{
			if (_initialized)
			{
				RefreshControls();
				return;
			}
			GraphicsSettings defaults = ReadRuntimeSettings();
			_pendingSettings = ReadSavedSettings(defaults);
			ApplySettings(_pendingSettings);
			_originalSettings = _pendingSettings;
			_initialized = true;
			RefreshControls();
		}

		private static GraphicsSettings ReadRuntimeSettings()
		{
			int resolutionWidth = ((Screen.width > 0) ? Screen.width : Screen.currentResolution.width);
			int resolutionHeight = ((Screen.height > 0) ? Screen.height : Screen.currentResolution.height);
			return new GraphicsSettings
			{
				fullscreenMode = GetCurrentFullscreenOption(),
				resolutionWidth = resolutionWidth,
				resolutionHeight = resolutionHeight,
				fov = GetCurrentFov(),
				viewDistance = GetCurrentViewDistanceOption(),
				quality = GetQualityOption(QualitySettings.GetQualityLevel()),
				vsync = (QualitySettings.vSyncCount > 0)
			};
		}

		private static GraphicsSettings ReadSavedSettings(GraphicsSettings defaults)
		{
			int num = defaults.fullscreenMode;
			if (PlayerPrefs.HasKey("GAT.Graphics.FullscreenMode"))
			{
				num = PlayerPrefs.GetInt("GAT.Graphics.FullscreenMode", num);
			}
			else if (PlayerPrefs.HasKey("GAT.Graphics.Fullscreen"))
			{
				num = ((PlayerPrefs.GetInt("GAT.Graphics.Fullscreen", 0) == 0) ? 1 : 0);
			}
			return new GraphicsSettings
			{
				fullscreenMode = Mathf.Clamp(num, 0, FullscreenModes.Length - 1),
				resolutionWidth = PlayerPrefs.GetInt("GAT.Graphics.ResolutionWidth", defaults.resolutionWidth),
				resolutionHeight = PlayerPrefs.GetInt("GAT.Graphics.ResolutionHeight", defaults.resolutionHeight),
				fov = Mathf.Clamp(PlayerPrefs.GetFloat("GAT.Graphics.Fov", defaults.fov), 60f, 120f),
				viewDistance = Mathf.Clamp(PlayerPrefs.GetInt("GAT.Graphics.ViewDistance", defaults.viewDistance), 0, ViewDistanceLodCounts.Length - 1),
				quality = Mathf.Clamp(PlayerPrefs.GetInt("GAT.Graphics.Quality", defaults.quality), 0, QualityNames.Length - 1),
				vsync = (PlayerPrefs.GetInt("GAT.Graphics.Vsync", defaults.vsync ? 1 : 0) != 0)
			};
		}

		private void BuildResolutionOptions()
		{
			_availableResolutions = Screen.resolutions;
			if (_availableResolutions == null || _availableResolutions.Length == 0)
			{
				_availableResolutions = new Resolution[1]
				{
					new Resolution
					{
						width = Mathf.Max(1, Screen.width),
						height = Mathf.Max(1, Screen.height)
					}
				};
			}
			if (this.resolution != null)
			{
				List<string> list = new List<string>(_availableResolutions.Length);
				for (int i = 0; i < _availableResolutions.Length; i++)
				{
					Resolution resolution = _availableResolutions[i];
					list.Add($"{resolution.width} x {resolution.height}");
				}
				this.resolution.ClearOptions();
				this.resolution.AddOptions(list);
			}
			ConfigureFovSlider();
		}

		private void ConfigureFovSlider()
		{
			if (fov != null)
			{
				fov.minValue = 60f;
				fov.maxValue = 120f;
				fov.wholeNumbers = true;
			}
		}

		private void BuildChoiceOptions()
		{
			ReplaceOptions(fullscreen, FullscreenNames);
			ReplaceOptions(viewDistance, ViewDistanceNames);
			ReplaceOptions(quality, QualityNames);
		}

		private static void ReplaceOptions(TMP_Dropdown dropdown, IReadOnlyList<string> options)
		{
			if (!(dropdown == null))
			{
				dropdown.ClearOptions();
				dropdown.AddOptions(new List<string>(options));
			}
		}

		private void RefreshControls()
		{
			_suppressCallbacks = true;
			if (fullscreen != null)
			{
				fullscreen.SetValueWithoutNotify(_pendingSettings.fullscreenMode);
			}
			if (resolution != null)
			{
				resolution.SetValueWithoutNotify(FindResolutionIndex(_pendingSettings.resolutionWidth, _pendingSettings.resolutionHeight));
			}
			if (fov != null)
			{
				fov.SetValueWithoutNotify(_pendingSettings.fov);
			}
			UpdateFovValue(_pendingSettings.fov);
			if (viewDistance != null)
			{
				viewDistance.SetValueWithoutNotify(_pendingSettings.viewDistance);
			}
			if (quality != null)
			{
				quality.SetValueWithoutNotify(_pendingSettings.quality);
			}
			if (vsync != null)
			{
				vsync.SetIsOnWithoutNotify(_pendingSettings.vsync);
			}
			_suppressCallbacks = false;
		}

		private void OnFullscreenChanged(int value)
		{
			if (_initialized && !_suppressCallbacks)
			{
				_pendingSettings.fullscreenMode = Mathf.Clamp(value, 0, FullscreenModes.Length - 1);
				ApplySettings(_pendingSettings);
			}
		}

		private void OnFovChanged(float value)
		{
			if (_initialized && !_suppressCallbacks)
			{
				_pendingSettings.fov = Mathf.Clamp(value, 60f, 120f);
				ApplyFov(_pendingSettings.fov);
				UpdateFovValue(_pendingSettings.fov);
			}
		}

		private void OnResolutionChanged(int value)
		{
			if (_initialized && !_suppressCallbacks && (uint)value < (uint)_availableResolutions.Length)
			{
				_pendingSettings.resolutionWidth = _availableResolutions[value].width;
				_pendingSettings.resolutionHeight = _availableResolutions[value].height;
				ApplySettings(_pendingSettings);
			}
		}

		private void OnViewDistanceChanged(int value)
		{
			if (_initialized && !_suppressCallbacks)
			{
				_pendingSettings.viewDistance = Mathf.Clamp(value, 0, ViewDistanceLodCounts.Length - 1);
				ApplyViewDistance(_pendingSettings.viewDistance);
			}
		}

		private void OnQualityChanged(int value)
		{
			if (_initialized && !_suppressCallbacks)
			{
				_pendingSettings.quality = Mathf.Clamp(value, 0, QualityNames.Length - 1);
				ApplyQuality(_pendingSettings.quality);
			}
		}

		private void OnVsyncChanged(bool value)
		{
			if (_initialized && !_suppressCallbacks)
			{
				_pendingSettings.vsync = value;
				ApplyVsync(_pendingSettings.vsync);
			}
		}

		private static void ApplySettings(GraphicsSettings settings)
		{
			ApplyQuality(settings.quality);
			ApplyViewDistance(settings.viewDistance);
			ApplyFov(settings.fov);
			ApplyVsync(settings.vsync);
			int num = Mathf.Clamp(settings.fullscreenMode, 0, FullscreenModes.Length - 1);
			Screen.SetResolution(settings.resolutionWidth, settings.resolutionHeight, FullscreenModes[num]);
		}

		private static void ApplyQuality(int option)
		{
			string[] names = QualitySettings.names;
			int num = -1;
			if (names != null)
			{
				for (int i = 0; i < names.Length; i++)
				{
					if (string.Equals(names[i], QualityNames[Mathf.Clamp(option, 0, QualityNames.Length - 1)], StringComparison.OrdinalIgnoreCase))
					{
						num = i;
						break;
					}
				}
			}
			if (num < 0 && names != null && names.Length != 0)
			{
				num = Mathf.Clamp(option, 0, names.Length - 1);
			}
			if (num >= 0 && num != QualitySettings.GetQualityLevel())
			{
				QualitySettings.SetQualityLevel(num, applyExpensiveChanges: true);
			}
		}

		private static void ApplyViewDistance(int option)
		{
			int num = Mathf.Clamp(option, 0, ViewDistanceLodCounts.Length - 1);
			World.heightfield?.SetLodCount(ViewDistanceLodCounts[num]);
			float viewDistanceMultiplier = ViewDistanceMultipliers[num];
			World.propChunkManager?.SetViewDistanceMultiplier(viewDistanceMultiplier);
			World.heightfieldMeshes?.SetViewDistanceMultiplier(viewDistanceMultiplier);
		}

		private static void ApplyFov(float value)
		{
			float num = Mathf.Clamp(value, 60f, 120f);
			Camera main = Camera.main;
			if (main != null)
			{
				main.fieldOfView = num;
			}
			PauseMenuBook.ActiveInstance?.ApplyFov(num);
		}

		private static void ApplyVsync(bool enabled)
		{
			QualitySettings.vSyncCount = (enabled ? 1 : 0);
		}

		private void UpdateFovValue(float value)
		{
			if (fovValue != null)
			{
				fovValue.text = $"{Mathf.RoundToInt(Mathf.Clamp(value, 60f, 120f))}°";
			}
		}

		private void SaveChanges()
		{
			if (_initialized)
			{
				PlayerPrefs.SetInt("GAT.Graphics.FullscreenMode", _pendingSettings.fullscreenMode);
				PlayerPrefs.SetInt("GAT.Graphics.ResolutionWidth", _pendingSettings.resolutionWidth);
				PlayerPrefs.SetInt("GAT.Graphics.ResolutionHeight", _pendingSettings.resolutionHeight);
				PlayerPrefs.SetFloat("GAT.Graphics.Fov", _pendingSettings.fov);
				PlayerPrefs.SetInt("GAT.Graphics.ViewDistance", _pendingSettings.viewDistance);
				PlayerPrefs.SetInt("GAT.Graphics.Quality", _pendingSettings.quality);
				PlayerPrefs.SetInt("GAT.Graphics.Vsync", _pendingSettings.vsync ? 1 : 0);
				PlayerPrefs.Save();
				_originalSettings = _pendingSettings;
			}
		}

		private void ResetChanges()
		{
			if (_initialized)
			{
				_pendingSettings = _originalSettings;
				ApplySettings(_pendingSettings);
				RefreshControls();
			}
		}

		private int FindResolutionIndex(int width, int height)
		{
			for (int i = 0; i < _availableResolutions.Length; i++)
			{
				if (_availableResolutions[i].width == width && _availableResolutions[i].height == height)
				{
					return i;
				}
			}
			int result = 0;
			long num = long.MaxValue;
			for (int j = 0; j < _availableResolutions.Length; j++)
			{
				long num2 = (long)_availableResolutions[j].width - (long)width;
				long num3 = (long)_availableResolutions[j].height - (long)height;
				long num4 = num2 * num2 + num3 * num3;
				if (num4 < num)
				{
					num = num4;
					result = j;
				}
			}
			return result;
		}

		private static int GetCurrentViewDistanceOption()
		{
			int num = ((World.heightfield != null) ? World.heightfield.LodCount : ViewDistanceLodCounts[1]);
			int result = 0;
			int num2 = int.MaxValue;
			for (int i = 0; i < ViewDistanceLodCounts.Length; i++)
			{
				int num3 = Mathf.Abs(ViewDistanceLodCounts[i] - num);
				if (num3 < num2)
				{
					num2 = num3;
					result = i;
				}
			}
			return result;
		}

		private static float GetCurrentFov()
		{
			Camera main = Camera.main;
			if (!(main != null))
			{
				return 90f;
			}
			return Mathf.Clamp(main.fieldOfView, 60f, 120f);
		}

		private static int GetCurrentFullscreenOption()
		{
			return Screen.fullScreenMode switch
			{
				FullScreenMode.Windowed => 1, 
				FullScreenMode.FullScreenWindow => 2, 
				_ => 0, 
			};
		}

		private static int GetQualityOption(int qualityIndex)
		{
			string[] names = QualitySettings.names;
			if (names != null && qualityIndex >= 0 && qualityIndex < names.Length)
			{
				for (int i = 0; i < QualityNames.Length; i++)
				{
					if (string.Equals(names[qualityIndex], QualityNames[i], StringComparison.OrdinalIgnoreCase))
					{
						return i;
					}
				}
			}
			return Mathf.Clamp(qualityIndex, 0, QualityNames.Length - 1);
		}

		private static bool SettingsEqual(GraphicsSettings first, GraphicsSettings second)
		{
			if (first.fullscreenMode == second.fullscreenMode && first.resolutionWidth == second.resolutionWidth && first.resolutionHeight == second.resolutionHeight && Mathf.Approximately(first.fov, second.fov) && first.viewDistance == second.viewDistance && first.quality == second.quality)
			{
				return first.vsync == second.vsync;
			}
			return false;
		}
	}
}
