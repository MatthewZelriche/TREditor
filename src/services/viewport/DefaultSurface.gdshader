shader_type spatial;
render_mode unshaded, fog_disabled;

uniform vec4 base_color : source_color;
uniform sampler2D base_color_texture : source_color, hint_default_white, filter_linear_mipmap, repeat_enable;
uniform bool missing_texture = false;

void fragment() {
	// View-space directions give each viewport its own studio lighting.
	vec3 normal = normalize(NORMAL);
	vec3 key_direction = normalize(vec3(-0.45, 0.60, 1.0));
	vec3 fill_direction = normalize(vec3(0.70, -0.45, 0.75));
	float key = max(dot(normal, key_direction), 0.0);
	float fill = max(dot(normal, fill_direction), 0.0);
	float brightness = 0.36 + 0.48 * key + 0.16 * fill;
	vec3 surface_color = texture(base_color_texture, UV).rgb;
	if (missing_texture) {
		vec2 tile = floor(UV * 4.0);
		float checker = mod(tile.x + tile.y, 2.0);
		surface_color = mix(vec3(1.0, 0.0, 1.0), vec3(0.04), checker);
	}
	ALBEDO = base_color.rgb * surface_color * brightness;
}
