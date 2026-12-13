# PASTED001 - The embed option is not a boolean

An additional file has an `embed` option, but the value is not `true` or
`false`. Pasted reads the option as a boolean, so anything else is not an
embedding instruction. The diagnostic reads,

```text
Templates/Greet.txt(1,1): warning PASTED001: The embed option for
Templates/Greet.txt is 'yes', which is not a boolean. The file was not
embedded.
```

The squiggle is drawn on the file itself, because that is the file the option
was written for.

```editorconfig
[Templates/Greet.txt]
embed = yes      # PASTED001
embed = true     # embeds
embed = false    # skips the file, quietly
```

Nothing is generated for the file, and the constant you expected is simply not
there. Write `true` or `false`. Case does not matter.
