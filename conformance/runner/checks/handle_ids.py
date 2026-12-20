# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Ids of several values in the schema sources of a case (specs/Schemas.md#ids-of-several-values)."""
import re
from core.corpus import InvalidDocument

ID = re.compile(r'\bwith\s+id\s+:(\w+)')
ALIAS = re.compile(r'\btype\s+:(\w+)\s+(?:named\s+)?as\s+:(\w+)')


def holds_values(sources):
    """Whether a handle type has an id of a List or a schema, through named types too."""
    aliases = {name: target for source in sources for name, target in ALIAS.findall(source)}
    for source in sources:
        for name in ID.findall(source):
            for _ in range(len(aliases)):
                name = aliases.get(name, name)
            if name not in ('Number', 'Text'):
                return True
    return False


def key(raw, label, value):
    """A handle id: a Text, an integer, or the value of an id of several values, which the adapter gives the type."""
    if isinstance(raw, str):
        return raw
    if isinstance(raw, dict):
        return value(raw)
    if type(raw) is not int or not -2**63 <= raw < 2**63:
        raise InvalidDocument('Expected an integer: ' + label)
    return raw


def normalized(node, value):
    """A prepared step with the ids of handles that are values in the form the adapters read."""
    if isinstance(node, list):
        return [normalized(item, value) for item in node]
    if not isinstance(node, dict):
        return node
    return {name: value(item) if name == 'id' and isinstance(item, dict) else normalized(item, value) for name, item in node.items()}
