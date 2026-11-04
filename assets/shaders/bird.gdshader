// Low-poly bird (one MultiMesh for all of them). Per-instance custom data:
// r = flap amount (0 glide .. 1 hard flapping), g = flap phase, b = wing fold (perched).
shader_type spatial;
render_mode cull_disabled;

uniform vec4 body_color : source_color = vec4(0.16, 0.16, 0.18, 1.0);
uniform vec4 wing_color : source_color = vec4(0.32, 0.32, 0.35, 1.0);
uniform float flap_rate = 30.0; // rad/s, ~5 wingbeats per second

varying float v_wing;

void vertex() {
	float span = abs(VERTEX.x);
	float wing = smoothstep(0.05, 0.3, span);
	float fold = INSTANCE_CUSTOM.b;
	// Folded wings tuck in along the body.
	VERTEX.x = sign(VERTEX.x) * mix(span, 0.05 + span * 0.15, fold * wing);
	VERTEX.z += fold * wing * span * 0.35;
	float beat = sin(TIME * flap_rate + INSTANCE_CUSTOM.g);
	VERTEX.y += beat * INSTANCE_CUSTOM.r * span * 0.9 * (1.0 - fold);
	v_wing = wing;
}

void fragment() {
	ALBEDO = mix(body_color.rgb, wing_color.rgb, v_wing);
	ROUGHNESS = 0.9;
}
