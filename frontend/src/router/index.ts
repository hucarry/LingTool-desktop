import { createRouter, createWebHashHistory } from 'vue-router';

export const router = createRouter({
  history: createWebHashHistory(),
  routes: [
    {
      path: '/workflows',
      name: 'workflows',
      component: () => import('../views/WorkflowsView.vue'),
    },
    { path: '/runtimes', name: 'runtimes', component: () => import('../views/RuntimesView.vue') },
    { path: '/plugins', name: 'plugins', component: () => import('../views/PluginsView.vue') },
    {
      path: '/',
      redirect: '/python',
    },
    {
      path: '/python',
      alias: '/workspace',
      name: 'pythonPackages',
      component: () => import('../views/EnvironmentView.vue'),
    },
    {
      path: '/tools',
      name: 'tools',
      component: () => import('../views/ToolsView.vue'),
    },
    {
      path: '/tools/new',
      name: 'addTool',
      component: () => import('../views/AddToolView.vue'),
    },
    {
      path: '/settings',
      name: 'settings',
      component: () => import('../views/SettingsView.vue'),
    },
    {
      path: '/ai-settings',
      name: 'aiSettings',
      component: () => import('../views/AiSettingsView.vue'),
    },
  ],
});
