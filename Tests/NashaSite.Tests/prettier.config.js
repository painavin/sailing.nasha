// @ts-check
import site from '../../Webs/NashaSite/prettier.config.js';

/** @type {import('prettier').Config} */
export default {
  ...site,
  tailwindStylesheet: '../../Webs/NashaSite/src/styles/global.css',
};
