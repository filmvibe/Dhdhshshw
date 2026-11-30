using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace GAT
{
	public static class TextureFormatSupport
	{
		private static readonly HashSet<string> loggedUnsupportedFormats = new HashSet<string>();

		private static readonly HashSet<string> loggedFallbackFormats = new HashSet<string>();

		public static bool IsSupported(string owner, string textureName, GraphicsFormat format, GraphicsFormatUsage usage, Object context = null)
		{
			if (format != GraphicsFormat.None && SystemInfo.IsFormatSupported(format, usage))
			{
				return true;
			}
			string item = owner + "|" + format.ToString() + "|" + usage;
			if (loggedUnsupportedFormats.Add(item))
			{
				Debug.LogError($"[{owner}] Texture format {format} is unsupported for {textureName} " + $"with usage {usage} on {SystemInfo.graphicsDeviceName} " + $"({SystemInfo.graphicsDeviceType}, shader level {SystemInfo.graphicsShaderLevel}).", context);
			}
			return false;
		}

		public static GraphicsFormat SelectFormat(string owner, string textureName, GraphicsFormat requested, GraphicsFormat fallback, GraphicsFormatUsage usage, Object context = null)
		{
			if (requested != GraphicsFormat.None && SystemInfo.IsFormatSupported(requested, usage))
			{
				return requested;
			}
			string text = owner + "|" + requested.ToString() + "|" + usage;
			if (fallback != GraphicsFormat.None && SystemInfo.IsFormatSupported(fallback, usage))
			{
				if (loggedFallbackFormats.Add(text + "|" + fallback))
				{
					Debug.LogWarning($"[{owner}] Texture format {requested} is unsupported for {textureName} " + $"with usage {usage}; using format-only fallback {fallback} on " + $"{SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}).", context);
				}
				return fallback;
			}
			if (loggedUnsupportedFormats.Add(text))
			{
				Debug.LogError($"[{owner}] Texture format {requested} is unsupported for {textureName} " + $"with usage {usage}, and fallback format {fallback} is also unavailable " + $"on {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}).", context);
			}
			return GraphicsFormat.None;
		}
	}
}
