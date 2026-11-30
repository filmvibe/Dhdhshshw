using System;
using System.Collections;
using System.Linq;
using UnityEngine;

[DisallowMultipleComponent]
public class SkyManager : MonoBehaviour
{
	public static Color ambientColor = Color.white;

	public static Color ambientAddColor = Color.black;

	public static Color fogColor = Color.white;

	public static float fogStart;

	public static float fogEnd = 1000f;

	public static float fogHeight = 255f;

	public static float skyFog = 0f;

	public static float currentCloudDensity = 0.27f;

	public static float currentCloudVolumetric = 96f;

	public static Color currentCloudColor1 = new Color(1f, 1f, 1f, 0f);

	public static Color currentCloudColor2 = new Color(2.9960785f, 2.9960785f, 2.9960785f, 64f / 255f);

	public Material skyMaterial;

	public Light sunLight;

	[SerializeField]
	public SkySettings skySettings;

	[Header("Default Clouds")]
	[Range(0f, 1f)]
	[SerializeField]
	private float cloudDensity = 0.27f;

	[Range(0f, 200f)]
	[SerializeField]
	private float cloudVolumetric = 96f;

	[ColorUsage(true, true)]
	[SerializeField]
	private Color cloudColor1 = new Color(1f, 1f, 1f, 0f);

	[ColorUsage(true, true)]
	[SerializeField]
	private Color cloudColor2 = new Color(2.9960785f, 2.9960785f, 2.9960785f, 64f / 255f);

	[Range(0f, 24f)]
	[SerializeField]
	private float timeOfDay = 12f;

	[NonSerialized]
	public SkySettings.SkyFrame[] orderedFrames = new SkySettings.SkyFrame[0];

	private Coroutine currentLerpCoroutine;

	private Coroutine skyFrameOverrideBlendCoroutine;

	private SkyFrameOverride activeSkyFrameOverride;

	private float skyFrameOverrideBlend;

	private void OnEnable()
	{
		ambientAddColor = Color.black;
		RebuildOrderedFrames();
		Apply(orderedFrames, timeOfDay);
	}

	public void RebuildOrderedFrames()
	{
		if (skySettings == null || skySettings.frames == null || skySettings.frames.Length == 0)
		{
			orderedFrames = new SkySettings.SkyFrame[0];
			return;
		}
		orderedFrames = (from f in skySettings.frames
			where f != null
			orderby f.timeOfDay
			select f).ToArray();
	}

	public void Apply(SkySettings.SkyFrame[] _orderedFrames, float _timeOfDay)
	{
		if (_orderedFrames != null && _orderedFrames.Length != 0)
		{
			float num = 1f;
			float num2 = 1f;
			float num3 = 1f;
			EvaluateTints(_orderedFrames, _timeOfDay, out var sky, out var sun, out var cloud, out var atmosphereThickness, out var lightColor, out var value, out var a, out var a2, out var a3, out var num4);
			Color color = ambientColor;
			float a4 = cloudDensity;
			float a5 = cloudVolumetric;
			Color a6 = cloudColor1;
			Color a7 = cloudColor2;
			if (activeSkyFrameOverride != null && skyFrameOverrideBlend > 0f)
			{
				a = Mathf.Lerp(a, activeSkyFrameOverride.fogStart, skyFrameOverrideBlend);
				a2 = Mathf.Lerp(a2, activeSkyFrameOverride.fogEnd, skyFrameOverrideBlend);
				a3 = Mathf.Lerp(a3, activeSkyFrameOverride.fogHeight, skyFrameOverrideBlend);
				a4 = Mathf.Lerp(a4, activeSkyFrameOverride.cloudDensity, skyFrameOverrideBlend);
				a5 = Mathf.Lerp(a5, activeSkyFrameOverride.cloudVolumetric, skyFrameOverrideBlend);
				a6 = Color.Lerp(a6, activeSkyFrameOverride.cloudColor1, skyFrameOverrideBlend);
				a7 = Color.Lerp(a7, activeSkyFrameOverride.cloudColor2, skyFrameOverrideBlend);
				num4 = Mathf.Lerp(num4, activeSkyFrameOverride.skyFog, skyFrameOverrideBlend);
				num = Mathf.Lerp(1f, activeSkyFrameOverride.ambientIntensity, skyFrameOverrideBlend);
				num2 = Mathf.Lerp(1f, activeSkyFrameOverride.fogIntensity, skyFrameOverrideBlend);
				num3 = Mathf.Lerp(1f, activeSkyFrameOverride.sunIntensity, skyFrameOverrideBlend);
			}
			Color color2 = color * num;
			value.r *= num2;
			value.g *= num2;
			value.b *= num2;
			Shader.SetGlobalColor(Constants.skyTintID, sky);
			Shader.SetGlobalColor(Constants.sunTintID, sun);
			Shader.SetGlobalColor(Constants.cloudTintID, cloud);
			Shader.SetGlobalColor(Constants.fogColorID, value);
			Shader.SetGlobalFloat(Constants.atmosphereThicknessID, atmosphereThickness);
			Shader.SetGlobalFloat(Constants.skyFogID, num4);
			Shader.SetGlobalFloat(Constants.skySunVisibilityID, num3);
			if (skyMaterial != null)
			{
				skyMaterial.SetColor(Constants.skyTintID, sky);
				skyMaterial.SetColor(Constants.sunTintID, sun);
				skyMaterial.SetFloat(Constants.atmosphereThicknessID, atmosphereThickness);
			}
			fogColor = value;
			fogStart = a;
			fogEnd = a2;
			fogHeight = a3;
			skyFog = num4;
			ambientColor = color2 + ambientAddColor;
			currentCloudDensity = a4;
			currentCloudVolumetric = a5;
			currentCloudColor1 = a6;
			currentCloudColor2 = a7;
			if (sunLight != null)
			{
				float x = _timeOfDay / 24f * 360f - 90f;
				sunLight.transform.rotation = Quaternion.Euler(x, 0f, 0f);
				sunLight.color = lightColor;
				sunLight.intensity = num3;
			}
		}
	}

	public void SetAmbientAddColor(Color addColor)
	{
		ambientAddColor = addColor;
		Apply(orderedFrames, timeOfDay);
	}

	private void EvaluateTints(SkySettings.SkyFrame[] _orderedFrames, float t, out Color sky, out Color sun, out Color cloud, out float atmosphereThickness, out Color lightColor, out Color fogColor, out float fogStart, out float fogEnd, out float fogHeight, out float skyFog)
	{
		int num = _orderedFrames.Length;
		if (num == 1)
		{
			sky = _orderedFrames[0].skyTint;
			sun = _orderedFrames[0].sunTint;
			cloud = _orderedFrames[0].cloudTint;
			atmosphereThickness = _orderedFrames[0].atmosphereThickness;
			ambientColor = _orderedFrames[0].ambience;
			lightColor = _orderedFrames[0].lightColor;
			fogColor = _orderedFrames[0].fogColor;
			fogStart = _orderedFrames[0].fogStart;
			fogEnd = _orderedFrames[0].fogEnd;
			fogHeight = _orderedFrames[0].fogHeight;
			skyFog = _orderedFrames[0].skyFog;
			return;
		}
		int num2 = 0;
		int num3 = 0;
		for (int i = 0; i < num; i++)
		{
			if ((float)_orderedFrames[i].timeOfDay > t)
			{
				num3 = i;
				num2 = (i - 1 + num) % num;
				break;
			}
			if (i == num - 1)
			{
				num2 = num - 1;
				num3 = 0;
			}
		}
		SkySettings.SkyFrame skyFrame = _orderedFrames[num2];
		SkySettings.SkyFrame skyFrame2 = _orderedFrames[num3];
		float num4 = skyFrame.timeOfDay;
		float num5 = skyFrame2.timeOfDay;
		float value;
		if (num5 > num4)
		{
			float num6 = num5 - num4;
			value = (t - num4) / num6;
		}
		else
		{
			float num6 = 24f - num4 + num5;
			value = ((t >= num4) ? ((t - num4) / num6) : ((t + 24f - num4) / num6));
		}
		value = Mathf.Clamp01(value);
		sky = Color.Lerp(skyFrame.skyTint, skyFrame2.skyTint, value);
		sun = Color.Lerp(skyFrame.sunTint, skyFrame2.sunTint, value);
		cloud = Color.Lerp(skyFrame.cloudTint, skyFrame2.cloudTint, value);
		atmosphereThickness = Mathf.Lerp(skyFrame.atmosphereThickness, skyFrame2.atmosphereThickness, value);
		ambientColor = Color.Lerp(skyFrame.ambience, skyFrame2.ambience, value);
		lightColor = Color.Lerp(skyFrame.lightColor, skyFrame2.lightColor, value);
		fogColor = Color.Lerp(skyFrame.fogColor, skyFrame2.fogColor, value);
		fogStart = Mathf.Lerp(skyFrame.fogStart, skyFrame2.fogStart, value);
		fogEnd = Mathf.Lerp(skyFrame.fogEnd, skyFrame2.fogEnd, value);
		fogHeight = Mathf.Lerp(skyFrame.fogHeight, skyFrame2.fogHeight, value);
		skyFog = Mathf.Lerp(skyFrame.skyFog, skyFrame2.skyFog, value);
	}

	public void SetActiveSkyFrameOverride(SkyFrameOverride overrideFrame, float blendDuration)
	{
		blendDuration = Mathf.Max(0f, blendDuration);
		if (skyFrameOverrideBlendCoroutine != null)
		{
			StopCoroutine(skyFrameOverrideBlendCoroutine);
			skyFrameOverrideBlendCoroutine = null;
		}
		if (blendDuration <= 0f)
		{
			activeSkyFrameOverride = overrideFrame;
			skyFrameOverrideBlend = ((overrideFrame == null) ? 0f : 1f);
			Apply(orderedFrames, timeOfDay);
		}
		else if (overrideFrame == null)
		{
			if (activeSkyFrameOverride == null || skyFrameOverrideBlend <= 0f)
			{
				activeSkyFrameOverride = null;
				skyFrameOverrideBlend = 0f;
				Apply(orderedFrames, timeOfDay);
			}
			else
			{
				skyFrameOverrideBlendCoroutine = StartCoroutine(FadeOutSkyFrameOverride(blendDuration));
			}
		}
		else if ((object)activeSkyFrameOverride == overrideFrame)
		{
			skyFrameOverrideBlendCoroutine = StartCoroutine(BlendSkyFrameOverride(1f, blendDuration));
		}
		else if (activeSkyFrameOverride != null && skyFrameOverrideBlend > 0f)
		{
			skyFrameOverrideBlendCoroutine = StartCoroutine(ReplaceSkyFrameOverride(overrideFrame, blendDuration));
		}
		else
		{
			activeSkyFrameOverride = overrideFrame;
			skyFrameOverrideBlend = 0f;
			skyFrameOverrideBlendCoroutine = StartCoroutine(BlendSkyFrameOverride(1f, blendDuration));
		}
	}

	public void ReapplySkyFrameOverride(SkyFrameOverride overrideFrame)
	{
		if ((object)activeSkyFrameOverride == overrideFrame)
		{
			Apply(orderedFrames, timeOfDay);
		}
	}

	private IEnumerator FadeOutSkyFrameOverride(float blendDuration)
	{
		yield return BlendSkyFrameOverride(0f, blendDuration);
		activeSkyFrameOverride = null;
		skyFrameOverrideBlendCoroutine = null;
		Apply(orderedFrames, timeOfDay);
	}

	private IEnumerator ReplaceSkyFrameOverride(SkyFrameOverride overrideFrame, float blendDuration)
	{
		yield return BlendSkyFrameOverride(0f, blendDuration);
		activeSkyFrameOverride = overrideFrame;
		yield return BlendSkyFrameOverride(1f, blendDuration);
		skyFrameOverrideBlendCoroutine = null;
	}

	private IEnumerator BlendSkyFrameOverride(float targetBlend, float blendDuration)
	{
		float startingBlend = skyFrameOverrideBlend;
		float elapsed = 0f;
		while (elapsed < blendDuration)
		{
			elapsed += Time.deltaTime;
			skyFrameOverrideBlend = Mathf.Lerp(startingBlend, targetBlend, Mathf.Clamp01(elapsed / blendDuration));
			Apply(orderedFrames, timeOfDay);
			yield return null;
		}
		skyFrameOverrideBlend = targetBlend;
		Apply(orderedFrames, timeOfDay);
	}

	public void LerpToTime(float targetTime, float lerpDuration)
	{
		if (currentLerpCoroutine != null)
		{
			StopCoroutine(currentLerpCoroutine);
		}
		targetTime = Mathf.Repeat(targetTime, 24f);
		currentLerpCoroutine = StartCoroutine(LerpToTimeCoroutine(targetTime, lerpDuration));
	}

	private IEnumerator LerpToTimeCoroutine(float targetTime, float lerpDuration)
	{
		float startTime = timeOfDay;
		float elapsed = 0f;
		while (elapsed < lerpDuration)
		{
			elapsed += Time.deltaTime;
			float t = Mathf.Clamp01(elapsed / lerpDuration);
			t = Tools.EaseInOutQuad(t);
			timeOfDay = Mathf.Lerp(startTime, targetTime, t);
			Apply(orderedFrames, timeOfDay);
			yield return null;
		}
		timeOfDay = targetTime;
		Apply(orderedFrames, timeOfDay);
		currentLerpCoroutine = null;
	}

	public void SetTimeOfDay(float newTimeOfDay)
	{
		timeOfDay = Mathf.Repeat(newTimeOfDay, 24f);
		Apply(orderedFrames, timeOfDay);
		if (currentLerpCoroutine != null)
		{
			StopCoroutine(currentLerpCoroutine);
			currentLerpCoroutine = null;
		}
	}
}
