# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import os

import jinja2

from shop.build import VARIANT


def render(templates: str) -> str:
    page = jinja2.Environment(loader=jinja2.FileSystemLoader(templates), autoescape=True).get_template("page.txt")
    return page.render(variant=VARIANT, jinja2=jinja2.__version__, pid=os.getpid())
