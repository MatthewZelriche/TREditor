shader_type spatial;
render_mode unshaded, fog_disabled;

uniform vec4 base_color : source_color;

void fragment() {
	// View-space directions give each viewport its own studio lighting.
	vec3 normal = normalize(NORMAL);
	vec3 key_direction = normalize(vec3(-0.45, 0.60, 1.0));
	vec3 fill_direction = normalize(vec3(0.70, -0.45, 0.75));
	float key = max(dot(normal, key_direction), 0.0);
	float fill = max(dot(normal, fill_direction), 0.0);
	float brightness = 0.36 + 0.48 * key + 0.16 * fill;
	ALBEDO = base_color.rgb * brightness;
}
