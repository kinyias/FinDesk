// @ts-check
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import fs from 'node:fs';
import path from 'node:path';

/**
 * Vite dev-only middleware so `npm run dev` still serves `/api/rag-chat`
 * while production builds output pure static HTML + Cloudflare Pages Functions (`functions/api/rag-chat.ts`).
 */
function devRagApiPlugin() {
	return {
		name: 'findesk-dev-rag-api',
		/** @param {import('vite').ViteDevServer} server */
		configureServer(server) {
			server.middlewares.use('/api/rag-chat', async (req, res, next) => {
				if (req.method !== 'POST') return next();
				try {
					const chunks = [];
					for await (const chunk of req) chunks.push(chunk);
					const rawBody = Buffer.concat(chunks).toString('utf8');

					let apiKey = process.env.GROQ_API_KEY;
					if (!apiKey) {
						const envPath = path.resolve(process.cwd(), '.env');
						if (fs.existsSync(envPath)) {
							const match = fs.readFileSync(envPath, 'utf8').match(/^GROQ_API_KEY=(.+)$/m);
							if (match) apiKey = match[1].trim().replace(/^['"]|['"]$/g, '');
						}
					}

					const mod = await server.ssrLoadModule('/src/lib/ragHandler.ts');
					const webReq = new Request('http://localhost/api/rag-chat', {
						method: 'POST',
						headers: { 'Content-Type': 'application/json' },
						body: rawBody,
					});
					const webRes = await mod.handleRagChatRequest(webReq, apiKey);
					res.statusCode = webRes.status;
					res.setHeader('Content-Type', 'application/json');
					res.end(await webRes.text());
				} catch (err) {
					res.statusCode = 500;
					res.setHeader('Content-Type', 'application/json');
					res.end(JSON.stringify({ error: err instanceof Error ? err.message : 'Dev RAG error' }));
				}
			});
		},
	};
}

// https://starlight.astro.build/reference/configuration/
export default defineConfig({
	vite: {
		plugins: [devRagApiPlugin()],
	},
	integrations: [
		starlight({
			title: 'Hướng dẫn FinDesk',
			description: 'Sổ tay hướng dẫn sử dụng phần mềm Kế toán & Bán hàng Nội địa FinDesk dành cho Chủ cửa hàng, Kế toán và Thu ngân.',
			logo: {
				src: './src/assets/findesk-logo.svg',
				alt: 'FinDesk Logo',
			},
			favicon: '/favicon.svg',
			head: [
				{
					tag: 'script',
					attrs: {
						defer: true,
						src: 'https://kinyias-traffico.vercel.app/script.js',
						'data-website-id': '898fa23a-f3d1-45d2-8926-af0ec22975aa',
					},
				},
			],
			defaultLocale: 'root',
			locales: {
				root: {
					label: 'Tiếng Việt',
					lang: 'vi',
				},
			},
			customCss: ['./src/styles/custom.css'],
			components: {
				Footer: './src/components/FooterWithChat.astro',
			},
			tableOfContents: {
				minHeadingLevel: 2,
				maxHeadingLevel: 3,
			},
			sidebar: [
				{
					label: 'Làm quen với FinDesk',
					items: [
						{ label: 'Giới thiệu & Phân quyền sử dụng', slug: 'getting-started/overview' },
						{ label: 'Cài đặt & Kết nối máy mạng LAN', slug: 'getting-started/install-and-lan' },
					],
				},
				{
					label: 'Hướng dẫn Theo Màn hình',
					items: [
						{
							label: '1. Đăng nhập & Màn hình Tổng quan',
							slug: 'user-guide/login-and-overview',
						},
						{
							label: '2. Hàng hóa, Khách hàng & NCC',
							slug: 'user-guide/products-and-partners',
						},
						{
							label: '3. Bán hàng POS, Hóa đơn & In 2 mẫu',
							slug: 'user-guide/pos-and-sales',
							badge: { text: 'Phổ biến', variant: 'tip' },
						},
						{
							label: '4. Nhập hàng & Trả hàng',
							slug: 'user-guide/purchases-and-returns',
						},
						{
							label: '5. Sổ quỹ & Báo cáo Kế toán',
							slug: 'user-guide/cashbook-and-reports',
						},
						{
							label: '6. Thiết lập Máy in, VietQR & Sao lưu',
							slug: 'user-guide/system-settings',
						},
					],
				},
				{
					label: 'Hỗ trợ & Xử lý Sự cố',
					items: [
						{ label: 'Câu hỏi thường gặp & Xử lý lỗi', slug: 'support/troubleshooting-and-faq' },
					],
				},
			],
		}),
	],
});
