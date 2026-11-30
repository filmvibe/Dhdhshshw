FamilyTime Build37 - extraction (Unity 6000.2.12f1, Mono)
01_code_csharp        decompiled Assembly-CSharp: one .cs per class (277)
02_textures           Texture2D -> PNG (one per texture)      02b_data_textures: half-float GAT data (.npy/.raw/.json)
03_sprites            Sprite -> PNG
04_meshes             Mesh -> .obj (one per mesh) + _meta/*.json
05_audio              AudioClip -> .wav (one per clip)
06_animations         AnimationClip -> .json
07_animator_controllers / 07b_avatars   -> .json
08_materials  09_shaders  09b_vfx  10_fonts  11_textassets
12_scene_objects      every GameObject/Component as its own JSON, scene_positions.csv (X,Y,Z), _hierarchy_tree.txt
13_monobehaviours     MonoBehaviour data grouped by script name   13b_monoscripts
14_settings_and_misc  Unity manager/settings objects
15_scene_yaml_assetripper  SampleScene.unity (YAML) + ProjectSettings
99_raw_fallback       PlayerSettings (raw bytes). Note: 16 MonoBehaviours that could not be parsed are kept as .bin inside 13_monobehaviours
_REPORT.txt           full export report
