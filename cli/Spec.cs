using System.Text.Json;
using System.Text.Json.Nodes;

namespace TModLabCli;

/// <summary>spec/ops.json is the only description of the format: validation, help and the JSON schema come from it.</summary>
static class Spec
{
	public static readonly JsonObject Data = Load();
	static JsonObject Load() {
		using var s = typeof(Spec).Assembly.GetManifestResourceStream("ops.json");
		return JsonNode.Parse(s).AsObject();
	}

	static readonly JsonDocumentOptions relaxed = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
	public static JsonObject Op(string name) => Data["ops"].AsArray().FirstOrDefault(o => (string)o["op"] == name)?.AsObject();
	public static IEnumerable<string> OpNames => Data["ops"].AsArray().Select(o => (string)o["op"]);

	public static JsonNode Parse(string text, string where) {
		try {
			return JsonNode.Parse(text, null, relaxed) ?? throw new LabException($"{where} is empty.", Exit.Usage);
		}
		catch (JsonException e) {
			throw new LabException($"{where} is not valid JSON: {e.Message}", Exit.Usage);
		}
		catch (ArgumentException e) {
			throw new LabException($"{where} repeats a key: {e.Message}", Exit.Usage);
		}
	}

	/// <summary>A file holds one scenario, a list of them, or {"scenarios":[...]}.</summary>
	public static List<JsonObject> LoadScenarios(IEnumerable<string> paths) {
		var list = new List<JsonObject>();
		var problems = new List<string>();
		foreach (string path in paths) {
			string[] files = Directory.Exists(path) ? Directory.GetFiles(path, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).ToArray() : File.Exists(path) ? new[] { path } : throw new LabException($"{path} does not exist.", Exit.Usage);
			foreach (string file in files) {
				var root = Parse(File.ReadAllText(file), file);
				var many = root as JsonArray ?? (root as JsonObject)?["scenarios"] as JsonArray;
				var found = many != null ? many.Select(x => x?.DeepClone()).ToArray() : new[] { root.DeepClone() };
				foreach (var x in found) {
					if (x is not JsonObject s) {
						problems.Add($"{file}: a scenario must be an object with \"name\" and \"steps\". A file holds one, or a list of them.");
						continue;
					}
					s.Remove("$schema");
					problems.AddRange(Check(s).Select(p => $"{file}: {p}"));
					list.Add(s);
				}
			}
		}
		foreach (var twice in list.GroupBy(s => s["name"]?.ToString()).Where(g => g.Count() > 1))
			problems.Add($"The name \"{twice.Key}\" is used {twice.Count()} times.");
		if (problems.Count > 0)
			throw new LabException("The scenarios have mistakes:\n  " + string.Join("\n  ", problems), Exit.Usage);
		return list.Count > 0 ? list : throw new LabException("There are no scenarios there.", Exit.Usage);
	}

	public static IEnumerable<string> Check(JsonObject s) {
		var shape = Data["scenario"].AsObject();
		string name = s["name"] is JsonValue v && v.TryGetValue(out string n) ? n : "(no name)";
		foreach (string p in Fields(s, shape, $"\"{name}\""))
			yield return p;
		foreach (string part in new[] { "world", "player" })
			if (s[part] is JsonObject o)
				foreach (string p in Fields(o, shape[part]["fields"].AsObject(), $"\"{name}\" {part}"))
					yield return p;
		if (s["steps"] is JsonArray steps) {
			if (steps.Count == 0)
				yield return $"\"{name}\" has no steps.";
			foreach (string p in Steps(steps, $"\"{name}\" "))
				yield return p;
		}
	}

	public static IEnumerable<string> Steps(JsonArray steps, string where) {
		for (int i = 0; i < steps.Count; i++) {
			string at = $"{where}step {i + 1}";
			if (steps[i] is not JsonObject step || step["op"] is not JsonValue v || !v.TryGetValue(out string op)) {
				yield return $"{at}: needs \"op\".";
				continue;
			}
			var spec = Op(op);
			if (spec == null) {
				yield return $"{at}: there is no operation \"{op}\".{Closest(op, OpNames)}";
				continue;
			}
			foreach (string p in Fields(step, spec["params"].AsObject(), $"{at} ({op})", "op", "note"))
				yield return p;
		}
	}

	static IEnumerable<string> Fields(JsonObject o, JsonObject shape, string where, params string[] extra) {
		foreach (var (key, value) in o) {
			if (extra.Contains(key))
				continue;
			if (shape[key] is not JsonObject field)
				yield return $"{where}: does not take \"{key}\".{Closest(key, shape.Select(x => x.Key))}";
			else if (value == null ? (string)field["type"] != "value" : !Fits(value, (string)field["type"]))
				yield return $"{where}: \"{key}\" must be {Describe((string)field["type"])}, not {value?.ToJsonString() ?? "null"}.";
			else if (field["enum"] is JsonArray options && !options.Any(x => (string)x == value.ToString()))
				yield return $"{where}: \"{key}\" must be one of {string.Join(", ", options.Select(x => x.ToString()))}.";
			else if ((string)field["type"] == "int" && long.Parse(value.ToJsonString()) < 0 && key is "ticks" or "timeout" or "times" or "stack")
				yield return $"{where}: \"{key}\" cannot be negative.";
		}
		foreach (var (key, field) in shape)
			if ((bool?)field["required"] == true && !o.ContainsKey(key))
				yield return $"{where}: missing \"{key}\": {field["doc"]}";
	}

	static bool Fits(JsonNode v, string type) {
		var kind = v.GetValueKind();
		bool text = kind == JsonValueKind.String, whole = kind == JsonValueKind.Number && int.TryParse(v.ToJsonString(), out _);
		return type switch {
			"string" or "probe" => text,
			"npc" => text,
			"int" => whole,
			"number" => kind == JsonValueKind.Number,
			"bool" => kind is JsonValueKind.True or JsonValueKind.False,
			"item" or "npc_type" or "projectile" or "buff" or "tile" or "wall" => text || whole,
			"strings" => v is JsonArray a && a.All(x => x?.GetValueKind() == JsonValueKind.String),
			"numbers" => v is JsonArray b && b.Count == 2 && b.All(x => x?.GetValueKind() == JsonValueKind.Number),
			"array" or "steps" => v is JsonArray,
			"object" or "position" => v is JsonObject,
			_ => true
		};
	}

	static string Describe(string type) => type switch {
		"int" => "a whole number", "number" => "a number", "bool" => "true or false", "strings" => "a list of texts", "numbers" => "[x, y]", "array" or "steps" => "a list",
		"object" => "an object", "position" => "a position like {\"dx\":5,\"dy\":0}", "item" or "npc_type" or "projectile" or "buff" or "tile" or "wall" => "a content name or id", _ => "a text"
	};

	public static string Closest(string s, IEnumerable<string> all) {
		var best = all.OrderBy(x => Distance(s.ToLowerInvariant(), x.ToLowerInvariant())).FirstOrDefault();
		return best != null && Distance(s.ToLowerInvariant(), best.ToLowerInvariant()) <= Math.Max(2, s.Length / 2) ? $" Did you mean \"{best}\"?" : "";
	}

	static int Distance(string a, string b) {
		var row = Enumerable.Range(0, b.Length + 1).ToArray();
		for (int i = 1; i <= a.Length; i++) {
			int prev = row[0];
			row[0] = i;
			for (int j = 1; j <= b.Length; j++) {
				int keep = row[j];
				row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
				prev = keep;
			}
		}
		return row[b.Length];
	}

	// ---- schema and help

	static JsonObject Type(JsonObject f) {
		var o = (string)f["type"] switch {
			"int" => new JsonObject { ["type"] = "integer" }, "number" => new JsonObject { ["type"] = "number" }, "bool" => new JsonObject { ["type"] = "boolean" },
			"string" or "probe" or "npc" => new JsonObject { ["type"] = "string" },
			"strings" => new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
			"numbers" => new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "number" }, ["minItems"] = 2, ["maxItems"] = 2 },
			"array" => new JsonObject { ["type"] = "array" }, "position" => new JsonObject { ["$ref"] = "#/$defs/position" }, "value" => new JsonObject(),
			"steps" => new JsonObject { ["type"] = "array", ["minItems"] = 1, ["items"] = new JsonObject { ["$ref"] = "#/$defs/step" } },
			"object" => Object(f["fields"].AsObject()),
			_ => new JsonObject { ["type"] = new JsonArray("string", "integer") }
		};
		o["description"] = (string)f["doc"];
		if (f["enum"] != null)
			o["enum"] = f["enum"].DeepClone();
		if (f["default"] != null)
			o["default"] = f["default"].DeepClone();
		return o;
	}

	static JsonObject Object(JsonObject fields) => new() {
		["type"] = "object", ["additionalProperties"] = false,
		["properties"] = new JsonObject(fields.Select(f => KeyValuePair.Create(f.Key, (JsonNode)Type(f.Value.AsObject())))),
		["required"] = new JsonArray(fields.Where(f => (bool?)f.Value["required"] == true).Select(f => (JsonNode)f.Key).ToArray())
	};

	public static JsonObject Schema() {
		var steps = new JsonArray();
		foreach (var op in Data["ops"].AsArray()) {
			var o = Object(op["params"].AsObject());
			o["title"] = (string)op["op"];
			o["description"] = (string)op["doc"];
			o["properties"]["op"] = new JsonObject { ["const"] = (string)op["op"] };
			o["properties"]["note"] = new JsonObject { ["type"] = "string", ["description"] = "Free comment." };
			o["required"].AsArray().Insert(0, "op");
			steps.Add(o);
		}
		var scenario = Object(Data["scenario"].AsObject());
		scenario["properties"]["$schema"] = new JsonObject { ["type"] = "string" };
		return new JsonObject {
			["$schema"] = "https://json-schema.org/draft/2020-12/schema", ["title"] = "tModLab scenario",
			["oneOf"] = new JsonArray(new JsonObject { ["$ref"] = "#/$defs/scenario" }, new JsonObject { ["type"] = "object", ["required"] = new JsonArray("scenarios"), ["additionalProperties"] = false, ["properties"] = new JsonObject { ["$schema"] = new JsonObject { ["type"] = "string" }, ["scenarios"] = new JsonObject { ["type"] = "array", ["minItems"] = 1, ["items"] = new JsonObject { ["$ref"] = "#/$defs/scenario" } } } }),
			["$defs"] = new JsonObject {
				["scenario"] = scenario, ["step"] = new JsonObject { ["oneOf"] = steps },
				["position"] = new JsonObject { ["type"] = "object", ["description"] = (string)Data["position"]["doc"], ["additionalProperties"] = false, ["properties"] = new JsonObject { ["x"] = Num(), ["y"] = Num(), ["dx"] = Num(), ["dy"] = Num(), ["npc"] = new JsonObject { ["type"] = "string" }, ["projectile"] = new JsonObject { ["type"] = "string" }, ["spawn"] = new JsonObject { ["type"] = "boolean" } } }
			}
		};
		static JsonObject Num() => new() { ["type"] = "number" };
	}

	/// <summary>Reference in Markdown: docs/REFERENCE.md and "tmodlab ops".</summary>
	public static string Reference(string only) {
		var t = new System.Text.StringBuilder();
		string Default(JsonNode f) => (bool?)f["required"] == true ? "**required**" : f["default"] != null ? $"default `{f["default"].ToJsonString()}`" : "optional";
		void Table(JsonObject fields) {
			foreach (var (k, f) in fields)
				t.AppendLine($"- `{k}` ({f["type"]}, {Default(f)}): {f["doc"]}{(f["enum"] is JsonArray e ? " One of: " + string.Join(", ", e.Select(x => $"`{x}`")) + "." : "")}");
		}
		void One(JsonNode op) {
			t.AppendLine($"### {op["op"]}").AppendLine().AppendLine((string)op["doc"]).AppendLine();
			Table(op["params"].AsObject());
			t.AppendLine().AppendLine("```json").AppendLine(op["example"].ToJsonString()).AppendLine("```").AppendLine();
		}
		if (only != null) {
			One(Op(only) ?? throw new LabException($"There is no operation \"{only}\".{Closest(only, OpNames)}", Exit.Usage));
			return t.ToString();
		}
		t.AppendLine("# Reference").AppendLine().AppendLine("Written by `tmodlab ops` from `spec/ops.json`. Do not edit by hand.").AppendLine();
		t.AppendLine("## Scenario").AppendLine();
		foreach (var (k, f) in Data["scenario"].AsObject()) {
			t.AppendLine($"- `{k}` ({f["type"]}, {Default(f)}): {f["doc"]}{(f["enum"] is JsonArray e ? " One of: " + string.Join(", ", e.Select(x => $"`{x}`")) + "." : "")}");
			if (f["fields"] is JsonObject inner)
				foreach (var (k2, f2) in inner)
					t.AppendLine($"  - `{k2}` ({f2["type"]}, {Default(f2)}): {f2["doc"]}{(f2["enum"] is JsonArray e2 ? " One of: " + string.Join(", ", e2.Select(x => $"`{x}`")) + "." : "")}");
		}
		t.AppendLine().AppendLine("**Positions.** " + Data["position"]["doc"]).AppendLine().AppendLine("**Names.** " + Data["names"]["doc"]).AppendLine();
		t.AppendLine("## Probes").AppendLine().AppendLine("Used by expect, wait_until, expect_always, save, log and set.").AppendLine().AppendLine("| Probe | Reads | Example |").AppendLine("|---|---|---|");
		foreach (var p in Data["probes"].AsArray())
			t.AppendLine($"| `{p["probe"].ToString().Replace("|", "\\|")}` | {p["doc"]} | `{p["example"]}` |");
		t.AppendLine().AppendLine("## Operations").AppendLine();
		foreach (var op in Data["ops"].AsArray())
			One(op);
		return t.ToString();
	}
}
