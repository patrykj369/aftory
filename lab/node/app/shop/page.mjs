// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// An ES module that uses a CommonJS package (lodash) and an ESM one (nanoid).
import _ from 'lodash';
import { nanoid } from 'nanoid';
import build from './build.cjs';

const page = _.template('Lab app <%= variant %>, lodash <%= version %>, process <%= pid %>, request <%= id %>\n');

export const render = () => page({ variant: build.variant, version: _.VERSION, pid: process.pid, id: nanoid(8) });
