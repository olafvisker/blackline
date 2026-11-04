// Foliage that sways in the wind. Built from the model's own StandardMaterial3D (see ModelMesh):
// the whole plant bends with height (slow gusts) and leaves flutter (fast, small).
shader_type spatial;
render_mode cull_disabled;

uniform sampler2D albedo_texture : source_color, hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec4 albedo_color : source_color = vec4(1.0);
uniform float alpha_scissor = 0.5;
uniform float roughness = 0.9;
// Sideways movement (m) of a point 10 m above the ground.
uniform float sway = 0.25;
uniform float flutter = 0.035;
uniform vec2 wind_direction = vec2(0.92, 0.38);

void vertex() {
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 root = MODEL_MATRIX[3].xyz;
	float height = max(world.y - root.y + 2.0, 0.0);
	float bend = height * height / 100.0;
	float phase = dot(root.xz, vec2(0.13, 0.07));
	float gust = sin(TIME * 0.9 + phase) * 0.6 + sin(TIME * 2.3 + phase * 1.7) * 0.4;
	vec3 offset = vec3(wind_direction.x, 0.0, wind_direction.y) * (gust * 0.5 + 0.6) * sway * bend;
	offset += vec3(sin(TIME * 6.0 + world.x * 1.7 + world.y), sin(TIME * 7.3 + world.z * 1.9) * 0.5, cos(TIME * 5.3 + world.z * 1.3))
		* flutter * clamp(height - 2.0, 0.0, 1.0);
	VERTEX += inverse(mat3(MODEL_MATRIX)) * offset;
}

void fragment() {
	vec4 color = texture(albedo_texture, UV) * albedo_color;
	ALBEDO = color.rgb;
	ROUGHNESS = roughness;
	ALPHA = color.a;
	ALPHA_SCISSOR_THRESHOLD = alpha_scissor;
}
