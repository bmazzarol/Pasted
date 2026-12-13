# PASTED004 - Generator failure

A stage of the generator threw something Pasted did not expect. The diagnostic
reads,

```text
Templates/Greet.txt(1,1): error PASTED004: The Pasted generator failed for
Templates/Greet.txt: Object reference not set to an instance of an object
```

Before these rules existed, an exception like this surfaced as the generic
`AD0001` compiler warning, with no mention of the file that triggered it. The
generator now catches its own failures and reports them against the offending
file, so a single bad file no longer takes the whole generator down.

There is nothing to fix in your project when this appears. It is a bug in
Pasted. Open an issue with the file that caused it and the message shown.
