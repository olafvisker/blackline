// Triplanar PBR surface for level geometry built from scaled boxes. Textures are projected in
// metres along the object's own axes (rotation only, scale ignored), so stretched boxes keep the
// real texel size, moving objects carry their texture along, rotated objects get aligned textures, and grid-aligned neighbours stay seamless.
shader_type spatial;

uniform sampler2D albedo_texture : source_color, hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_texture : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D roughness_texture : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec4 albedo_color : source_color = vec4(1.0);
uniform float roughness = 1.0;
uniform float normal_strength = 0.7;
// Texture repeats per metre.
uniform float uv_scale = 0.33;
uniform float sharpness = 4.0;

varying vec3 v_position;
varying vec3 v_normal;
varying mat3 v_rotation;

void vertex() {
	mat3 rotation = mat3(normalize(MODEL_MATRIX[0].xyz), normalize(MODEL_MATRIX[1].xyz), normalize(MODEL_MATRIX[2].xyz));
	// Relative to the node origin: static level nodes sit at the origin (world space), while the
	// texture stays glued to moving groups (crane jibs, traffic) instead of swimming over them.
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz - NODE_POSITION_WORLD;
	v_position = transpose(rotation) * world * uv_scale;
	v_normal = normalize(NORMAL);
	v_rotation = rotation;
}

void fragment() {
	vec3 n = normalize(v_normal);
	vec3 weights = pow(abs(n), vec3(sharpness));
	weights /= weights.x + weights.y + weights.z;
	vec2 uv_x = v_position.zy, uv_y = v_position.xz, uv_z = v_position.xy;

	vec4 albedo = texture(albedo_texture, uv_x) * weights.x + texture(albedo_texture, uv_y) * weights.y + texture(albedo_texture, uv_z) * weights.z;
	ALBEDO = albedo.rgb * albedo_color.rgb;
	float rough = texture(roughness_texture, uv_x).r * weights.x + texture(roughness_texture, uv_y).r * weights.y + texture(roughness_texture, uv_z).r * weights.z;
	ROUGHNESS = clamp(rough * roughness, 0.0, 1.0);

	// Whiteout-blended triplanar normal map, in the object's rotated frame.
	vec3 tx = texture(normal_texture, uv_x).xyz * 2.0 - 1.0;
	vec3 ty = texture(normal_texture, uv_y).xyz * 2.0 - 1.0;
	vec3 tz = texture(normal_texture, uv_z).xyz * 2.0 - 1.0;
	// Normal maps are imported as two-channel (RG) textures: rebuild Z, then scale the strength.
	tx.xy *= normal_strength; ty.xy *= normal_strength; tz.xy *= normal_strength;
	tx.z = sqrt(max(1.0 - dot(tx.xy, tx.xy), 0.0));
	ty.z = sqrt(max(1.0 - dot(ty.xy, ty.xy), 0.0));
	tz.z = sqrt(max(1.0 - dot(tz.xy, tz.xy), 0.0));
	tx = vec3(tx.xy + n.zy, abs(tx.z) * n.x);
	ty = vec3(ty.xy + n.xz, abs(ty.z) * n.y);
	tz = vec3(tz.xy + n.xy, abs(tz.z) * n.z);
	vec3 local_normal = normalize(tx.zyx * weights.x + ty.xzy * weights.y + tz.xyz * weights.z);
	NORMAL = normalize((VIEW_MATRIX * vec4(v_rotation * local_normal, 0.0)).xyz);
}
