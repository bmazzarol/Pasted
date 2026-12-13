# PASTED002 - The generated name is not a valid identifier

Pasted turns a file into `const string <name>`. If the namespace, the class
name, or the field name is not something C# can compile, the generated source
would not parse. The diagnostic reads,

```text
Templates/2024-report.txt(1,1): error PASTED002: 2024_report is not a valid C#
identifier, so Templates/2024-report.txt cannot be embedded. Check the name
option.
```

The field name is derived from the file name when `name` is not set. Dashes and
dots in a file name become underscores, so `2024-report.txt` on its own is fine.
What is not fine is a name that C# cannot compile:

| Cause | Fix |
| --- | --- |
| the file name starts with a digit | set `name = report_2024` |
| the name is a C# keyword, such as `class` | set `name` to something else |
| `class_name` or `namespace` contains a dash | use underscores, or split the namespace with `.` |

```editorconfig
[Templates/2024-report.txt]
embed = true
name = report_2024   # generates public const string report_2024
```

The option that caused the problem is named in the message, so you do not have
to guess which one to fix. A file that trips this rule generates nothing, which
is deliberate: Pasted will not silently rename your constant.
