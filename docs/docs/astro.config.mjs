// @ts-check
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import node from '@astrojs/node';

// https://starlight.astro.build/reference/configuration/
export default defineConfig({
	adapter: node({ mode: 'standalone' }),
	integrations: [
		starlight({
			title: 'Hướng dẫn FinDesk',
			description: 'Sổ tay hướng dẫn sử dụng phần mềm Kế toán & Bán hàng Nội địa FinDesk dành cho Chủ cửa hàng, Kế toán và Thu ngân.',
			logo: {
				src: './src/assets/findesk-logo.svg',
				alt: 'FinDesk Logo',
			},
			favicon: '/favicon.svg',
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
