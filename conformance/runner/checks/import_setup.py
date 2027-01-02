# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Schemas a case's compiler knows, what they import and what scripts may import (specs/Conformance/MarkdownFormat.md#import-setup)."""
from core.corpus import InvalidDocument

FIELDS = ('schemas', 'imports', 'open')
KINDS = {'scriptApi', 'compileError', 'loadError', 'compileMetadata', 'bytecode', 'bytecodeSnapshot', 'functionApi', 'editing'}


def texts(raw, label):
    if not isinstance(raw, list) or any(not isinstance(text, str) for text in raw):
        raise InvalidDocument(label + ' is a sequence of texts')
    return list(raw)


def prepare(case):
    """The normalized setup of a case, or None. Every field is present; absent `schemas` and `open` are null."""
    present = [name for name in FIELDS if name in case.metadata]
    if not present:
        return None
    if case.kind not in KINDS:
        raise InvalidDocument('An import setup needs a compiled case: ' + case.id)
    if 'handles' in case.metadata and 'schemas' in present:
        raise InvalidDocument('A compiler has one schema set, that of handles or of schemas: ' + case.id)
    setup = {name: texts(case.metadata[name], name) if name in case.metadata else None for name in FIELDS}
    if setup['schemas'] == []:
        raise InvalidDocument('schemas name at least one source')
    if setup['open'] is not None and setup['schemas'] is None:
        raise InvalidDocument('open needs schemas')
    return {**setup, 'imports': setup['imports'] or []}
