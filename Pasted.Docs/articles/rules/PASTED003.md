# PASTED003 - Two files embed to the same constant

Two additional files end up with the same namespace, class name and field name.
They would both emit `public const string` with the same name in the same class,
which is a compile error in the generated code. The diagnostic reads,

```text
Templates/One.txt(1,1): error PASTED003: Templates/One.txt and Templates/Two.txt
both embed as Pasted.EmbeddedFiles.page. Set the name option so each file has
its own constant.
```

Every file in the collision is reported, each one located in its own file, so
either side of the pair can be fixed. Files that do not collide are unaffected,
so one duplicated name does not stop the rest of the embedding.

The collision is checked across namespace and class name as well, so two files
in different namespaces never collide. Nothing is generated for a colliding pair
until the names are made distinct.

```editorconfig
[Templates/One.txt]
embed = true
name = page

[Templates/Two.txt]
embed = true
name = page       # PASTED003
```

The collision is checked across namespace and class name as well, so two files
in different namespaces never collide. Nothing is generated for a colliding
pair until the names are made distinct.
