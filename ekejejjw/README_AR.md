# ملفات Family Time Build37: الإحداثيات والعظام والحركات

## 1_coordinates  (الإحداثيات الكاملة)
`scene_coordinates_full.csv` و`.json`: 1105 كائناً من level0 وsharedassets0 وresources.assets (كل Transform وRectTransform).
لكل كائن: المسار الكامل، الأب، المكونات (والسكربت)، المجسم والمواد، الموضع/الدوران/الحجم المحلي والعالمي (Unity)،
ومعها `roblox_x/y/z_studs` و`roblox_cframe_12` (12 رقماً جاهزة لـ CFrame.new).
تنبيه: مواقع قوالب rt_* مجرد "مواقف" خارج العالم، وليست أماكن ماب (الماب إجرائي).

## 2_bones  (العظام)
لكل Animator ملف `*_skeleton.json` و`.csv`: كل العظام (الإجمالي والتسكين) مع الأب والمسار وCRC32 للمسار
(هو نفسه الذي تستخدمه الحركات) وموضع/دوران/حجم محلي وبيانات bindpose.
`skin_weights/`: أوزان التسكين لكل مجسم (positions وuv وjoints وweights وsubmeshes).

## 3_animations  (الحركات)
18 clip. كل clip في ملف: مسار العظمة، الخاصية (position / rotation_quat / scale)، وقيمة كل إطار (baked بمعدل الـ clip).
`raw_curves/`: المفاتيح الخام (معاملات كثير حدود مكعب لكل مقطع).
`_animation_index.csv`: فهرس. حركات wolf_mama (11) من نوع Humanoid muscle curves، وليست دوران عظام.

## 4_rigged_fbx
8 شخصيات FBX بعظام وأوزان (بدون أنيميشن).

## التحويل من Unity إلى Roblox
موضع: (-x*3.571, y*3.571, z*3.571)   |   دوران كواترنيون: (x, -y, -z, w)   |   الحجم: بدون تغيير
